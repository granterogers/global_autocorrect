using System.IO;
using Path = System.IO.Path;
using GlobalAutocorrect.E2E.Support;
using Microsoft.Playwright;
using Xunit;

namespace GlobalAutocorrect.E2E;

/// <summary>
/// Feature A in browser editors (11.3.b). Playwright only opens the local pages in headed Edge (and Chrome) and reads results back
/// from the editor state; all typing is real SendInput, because Playwright's keyboard never reaches the hook (11.3.c).
/// </summary>
[Trait("Category", "E2E")]
[Collection("screen")]
public sealed class BrowserTests
{
    // "i" may already be "I" when the AI is asked (D55 fixes it instantly at the next space).
    private static string Model(string s) => s.Replace("i went their", "I went there").Replace("I went their", "I went there");

    /// <summary>Opens a local test page in headed Edge (channel "msedge") or Google Chrome (channel "chrome").</summary>
    internal static async Task<(IBrowser Browser, IPage Page, IPlaywright Pw)> Open(string page, string channel = "msedge", string query = "")
    {
        var pw = await Playwright.CreateAsync();
        string[] args = channel == "msedge"
            ? ["--no-first-run", "--disable-features=msEdgeSidebarV2"]
            : ["--no-first-run", "--no-default-browser-check", "--disable-search-engine-choice-screen"];
        var browser = await pw.Chromium.LaunchAsync(new() { Channel = channel, Headless = false, Args = args });
        var p = await browser.NewPageAsync();
        await p.GotoAsync(new Uri(Path.Combine(Desk.Repo, "tests", "pages", page + ".html")).AbsoluteUri + query);
        await p.WaitForFunctionAsync("typeof window.getText === 'function'");   // CKEditor 5 starts asynchronously
        await p.BringToFrontAsync();
        // Click the element that actually takes typing: ProseMirror, Quill and Slate render their own editable inside
        // #ed, CKEditor 5 replaces #ed with its own editor UI, and TinyMCE edits inside an iframe it puts after #ed.
        string target = page switch
        {
            "prosemirror" or "intercom" or "email" or "chat" => ".ProseMirror",   // D113, D122
            "ckeditor" => ".ck-editor__editable",
            "quill" => ".ql-editor",
            "tinymce" => "#ed_ifr",
            "slate" => "[data-slate-editor]",
            "tiptap" => ".tiptap",   // D215
            _ => "#ed",
        };
        await p.ClickAsync(target);   // a click is a session break, before any typing
        // D122: the email reply is typed above its signature, where the user clicks (the click above lands mid-box).
        if (page == "email") await p.EvaluateAsync("() => window.caretToTop()");
        await Task.Delay(1500);      // Chromium turns on full accessibility once UIA connects (10.6.d)
        return (browser, p, pw);
    }

    private static async Task<string> Text(IPage p) => (await p.EvaluateAsync<string>("window.getText()")).Replace('\u00a0', ' ').TrimEnd('\n');

    [Theory]
    [InlineData("textarea")]
    [InlineData("contenteditable")]
    [InlineData("prosemirror")]
    [InlineData("lexical")]
    [InlineData("ckeditor")]   // CKEditor 5: Microsoft Teams' message box
    [InlineData("quill")]
    [InlineData("tinymce")]    // self-hosted from npm, classic (iframe) mode
    [InlineData("slate")]      // React
    public Task R11_3_b_InstantAndAiFixesInBrowserEditors(string page) => FixesIn(page, "msedge");

    /// <summary>The same editors in Google Chrome (11.3.b): Chrome's own build and accessibility tree, not Edge's.</summary>
    [Theory]
    [InlineData("textarea")]
    [InlineData("contenteditable")]
    [InlineData("prosemirror")]
    [InlineData("lexical")]
    [InlineData("ckeditor")]
    [InlineData("quill")]
    [InlineData("tinymce")]
    [InlineData("slate")]
    public Task R11_3_b_InstantAndAiFixesInBrowserEditors_Chrome(string page) => FixesIn(page, "chrome");

    private static async Task FixesIn(string page, string channel)
    {
        Desk.RequireIdle();
        using var llm = new MockLlm(Model);
        using var app = new AppUnderTest(llm, label: $"{channel}-{page}");
        var (browser, p, pw) = await Open(page, channel);
        try
        {
            Desk.Type("i went their with teh dog. ");
            string got = "";
            for (int i = 0; i < 40 && got != "I went there with the dog."; i++)
            {
                await Task.Delay(150, TestContext.Current.CancellationToken);
                got = (await Text(p)).TrimEnd();
            }
            Assert.True(got == "I went there with the dog.", $"{channel}: got \"{got}\"; {app.Diagnostics()}");
            Assert.Equal(0, app.Desyncs);   // 11.3.d (checked first in spirit: a desync would also fail the line above)
        }
        finally
        {
            await browser.CloseAsync();
            pw.Dispose();
        }
    }

    /// <summary>
    /// D191 (user report, LinkedIn: "I sent you en email" not fixed): UI Automation reported the page as focused while the
    /// caret was in the message box, so the reader took the page's text (earlier messages, pictures as U+FFFC) and the AI
    /// gave up. With the caret in the box and focus on the page, the box's own text is read.
    /// </summary>
    [Fact]
    public async Task R10_6_D191_WithThePageFocusedTheBoxTheCaretIsInIsRead()
    {
        Desk.RequireIdle();
        var (browser, p, pw) = await Open("pagefocus");
        try
        {
            // No app runs here, so this reader is the first UI Automation client: Chromium builds its accessibility tree
            // only once one asks (10.6.d), and until then reports its window area as focused.
            var reader = new GlobalAutocorrect.Windows.Uia.UiaReader(1000);
            reader.Warm();
            var seen = new List<string>();
            int onDocument = 0;
            foreach (string how in new[] { "root", "iframe" })
            {
                Assert.True(await p.EvaluateAsync<bool>($"() => window.caretInBoxFocusOnPage('{how}')"), $"{how}: the page couldn't put the caret in the box with focus on the page");
                GlobalAutocorrect.Windows.Uia.UiaSnapshot s = reader.Read();
                int focusedType = 0;
                for (int i = 0; i < 10; i++)
                {
                    await Task.Delay(500, TestContext.Current.CancellationToken);
                    focusedType = reader.Automation.GetFocusedElement()?.CurrentControlType ?? 0;
                    s = reader.Read();
                    if (focusedType == 50030) break;   // UIA_DocumentControlTypeId: the page itself has focus
                }
                seen.Add($"{how}: focused type {focusedType}, read {s.Status} on '{s.ControlType}'");
                if (focusedType != 50030) continue;   // this way didn't give the page focus here
                onDocument++;
                Assert.True(s.CaretKnown, $"{how}: status {s.Status} on '{s.ControlType}'");
                string before = GlobalAutocorrect.Core.Targets.TextNorm.Normalise(s.Before);
                Assert.DoesNotContain("speak soon", before);   // not the page around the box
                Assert.DoesNotContain('￼', before);
                Assert.EndsWith("I sent you en email", before.TrimEnd());
            }
            Assert.True(onDocument > 0, "no way of setting it up gave the page (document) focus: " + string.Join("; ", seen));
        }
        finally
        {
            await browser.CloseAsync();
            pw.Dispose();
        }
    }

    /// <summary>
    /// D215 (user report 2026-12-04, Intercom in Edge: "HI", "dont", "gretae" left, fixes after Enter dropped, the keys held):
    /// Intercom's reply box is TipTap. With several lines in it the reader reported the caret unknown, so nothing could be
    /// corrected or placed there. The caret is found at the end of every kind of line Intercom has, whether the page set it
    /// or it was typed there, and with or without the box's textbox role. Every case is reported, not only the first miss.
    /// </summary>
    [Fact]
    public async Task R10_6_D215_TheCaretIsFoundInIntercomsTipTapBox()
    {
        Desk.RequireIdle();
        var misses = new List<string>();
        var seen = new List<string>();
        foreach (string q in new[] { "", "?role=0" })
        {
            var (browser, p, pw) = await Open("tiptap", "msedge", q);
            try
            {
                var reader = new GlobalAutocorrect.Windows.Uia.UiaReader(1000);
                reader.Warm();
                const string nb = " ";
                string[] lines = ["", "Hi All," + nb, "", "That's great news! Any other questions, please dont hesitate." + nb, "", "Have a gretae weekend." + nb, "", "Best wishes,"];
                string linesJs = System.Text.Json.JsonSerializer.Serialize(lines);
                var cases = new (string Name, int Line, string Where, string Ends)[]
                {
                    ("last line, end", -1, "end", "Best wishes,"),
                    ("middle line, end (no-break space)", 5, "end", "Have a gretae weekend."),
                    ("empty line", 6, "start", "Have a gretae weekend."),
                    ("first text line, end", 1, "end", "Hi All,"),
                };
                foreach (var c in cases)
                {
                    await p.EvaluateAsync($"() => window.setLines({linesJs})");
                    await p.EvaluateAsync($"() => window.caretAt({c.Line}, '{c.Where}')");
                    await Check($"page{q} set: {c.Name}", c.Ends);
                }
                // A selection holding only a paragraph break, as Chromium reported Intercom's caret: the caret is its end,
                // the start of the next line (line 6 is empty, so the text before it ends with line 5's).
                await p.EvaluateAsync($"() => window.setLines({linesJs})");
                await p.EvaluateAsync("() => window.edgeSelection(5)");
                await Check($"page{q} set: selection over a paragraph break", "Have a gretae weekend.");
                // Typed, as the user does: lines and Enters, the caret left at the end.
                await p.EvaluateAsync("() => window.setLines(['']) && window.caretAt(0, 'end')");
                await Task.Delay(300, TestContext.Current.CancellationToken);
                Desk.Type("HI All,\n\nPlease dont hesitate to reach out.\n\nHave a gretae weekend.\n\nBest wishes,");
                await Check($"page{q} typed: last line, end", "Best wishes,");
                Desk.Type("\n");
                await Check($"page{q} typed: new empty line", "Best wishes,");
                // What the user did: a word and a space (as a Tab completion leaves), a full stop, Enter, more text.
                Desk.Type("Thanks for everything ");
                await Check($"page{q} typed: after a trailing space", "Thanks for everything");
                Desk.Type(".\n");
                await Check($"page{q} typed: Enter after the full stop", "Thanks for everything .");
                Desk.Type("Sam");
                await Check($"page{q} typed: next line", "Sam");

                async Task Check(string name, string ends)
                {
                    // Chromium updates what UI Automation reports a moment after the page moves the caret: wait for it.
                    GlobalAutocorrect.Windows.Uia.UiaSnapshot s = reader.Read();
                    bool Ok(GlobalAutocorrect.Windows.Uia.UiaSnapshot x) => x.CaretKnown
                        && GlobalAutocorrect.Core.Targets.TextNorm.Normalise(x.Before).TrimEnd().EndsWith(ends, StringComparison.Ordinal);
                    for (int i = 0; i < 20 && !Ok(s); i++) { await Task.Delay(200, TestContext.Current.CancellationToken); s = reader.Read(); }
                    bool ok = Ok(s);
                    // The test's own text (never the user's): what was read before the caret, when it isn't what was expected.
                    string tail = s.CaretKnown ? s.Before[Math.Max(0, s.Before.Length - 40)..].Replace("\n", "⏎").Replace(' ', '·') : "";
                    string page = ok ? "" : await p.EvaluateAsync<string>("() => window.getText().slice(-40)");
                    seen.Add($"{name}: {s.Status} via {s.Source}{(ok ? "" : $" read=[{tail}] page=[{page.Replace("\n", "⏎").Replace(' ', '·')}] " + SelectionShape(reader))}");
                    if (!ok) misses.Add(name);
                }
            }
            finally
            {
                await browser.CloseAsync();
                pw.Dispose();
            }
        }
        Assert.True(misses.Count == 0, $"caret not found ({misses.Count}): {string.Join("; ", misses)}\nall: {string.Join("\n  ", seen)}");
    }

    /// <summary>What UI Automation gives for the focused field's selection: its ranges, whether each is collapsed, the
    /// length of its text, the shape of that text (never the words), and where it sits in the field.</summary>
    private static string SelectionShape(GlobalAutocorrect.Windows.Uia.UiaReader reader)
    {
        try
        {
            var el = reader.Automation.GetFocusedElement();
            if (el?.GetCurrentPattern(10014) is not Interop.UIAutomationClient.IUIAutomationTextPattern tp) return "[no text pattern]";
            var sel = tp.GetSelection();
            var doc = tp.DocumentRange;
            var parts = new List<string> { $"pattern2={el.GetCurrentPattern(10024) is not null}", $"ranges={sel?.Length ?? -1}" };
            for (int k = 0; sel is not null && k < sel.Length; k++)
            {
                var r = sel.GetElement(k);
                int cmp = r.CompareEndpoints(Interop.UIAutomationClient.TextPatternRangeEndpoint.TextPatternRangeEndpoint_Start, r, Interop.UIAutomationClient.TextPatternRangeEndpoint.TextPatternRangeEndpoint_End);
                string t = r.GetText(50) ?? "";
                var toStart = doc.Clone();
                toStart.MoveEndpointByRange(Interop.UIAutomationClient.TextPatternRangeEndpoint.TextPatternRangeEndpoint_End, r, Interop.UIAutomationClient.TextPatternRangeEndpoint.TextPatternRangeEndpoint_Start);
                string shape = new(t.Select(ch => ch switch { '\n' => '⏎', '\r' => '␍', ' ' => '·', '￼' => '▣', _ when char.IsLetter(ch) => 'a', _ => ch }).ToArray());
                parts.Add($"[{k}] startVsEnd={cmp} text({t.Length})=[{shape}] at={(toStart.GetText(-1) ?? "").Length}/{(doc.GetText(-1) ?? "").Length}");
            }
            return "[" + string.Join(" ", parts) + "]";
        }
        catch (Exception e) { return $"[selection read failed: {e.GetType().Name}]"; }
    }

    [Fact]
    public async Task R8_3_PasswordFieldsAreNeverTouched()
    {
        Desk.RequireIdle();
        using var llm = new MockLlm(Model);
        using var app = new AppUnderTest(llm);
        var (browser, p, pw) = await Open("password");
        try
        {
            Desk.Type("teh secret ");
            await Task.Delay(2500, TestContext.Current.CancellationToken);
            Assert.Equal("teh secret ", await p.EvaluateAsync<string>("window.getText()"));
            Assert.Equal(0, app.Corrections);
            Assert.Equal(0, llm.Requests);
        }
        finally
        {
            await browser.CloseAsync();
            pw.Dispose();
        }
    }
}
