using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using GlobalAutocorrect.E2E.Support;
using Xunit;

namespace GlobalAutocorrect.E2E;

/// <summary>
/// D208 (user, 2026-12-02: "brutal stress testing... all the different ways text is entered"): the stress fuzzer (D203)
/// edits mid-typing against a simulated field; this does it in real editors. Lines of every kind (prose, greetings,
/// sign-offs, lists in plain editors, links, prices, quotes) with typos are typed like a person, and now and then the
/// user edits before pausing, with keys that behave alike in every editor: Home then Ctrl+Right to put a word in, Ctrl+
/// Shift+Left to select the last word and type over it, Ctrl+Backspace and type it again, Ctrl+V to paste, End to go back.
/// A model of the text keeps every token as typed and as meant; at the end each must show one way or the other (a capital
/// allowed at a line start). Anything else is damage and fails. The model stand-in knows every typo's answer.
/// </summary>
[Trait("Category", "Editing")]   // nightly (e2e.yml "editing"): 13 editors would take the release gate past its time
public sealed class EditingTests
{
    private static readonly Dictionary<string, string> Typos = new(StringComparer.Ordinal)
    {
        ["meetign"] = "meeting", ["tomorow"] = "tomorrow", ["reprot"] = "report", ["pleese"] = "please", ["becuase"] = "because",
        ["fiished"] = "finished", ["budgte"] = "budget", ["delivrey"] = "delivery", ["custmoer"] = "customer", ["offcie"] = "office",
        ["mornign"] = "morning", ["regrads"] = "regards", ["thnaks"] = "thanks", ["laptpo"] = "laptop", ["contarct"] = "contract",
        ["togehter"] = "together", ["schedlue"] = "schedule", ["agneda"] = "agenda", ["invocie"] = "invoice", ["chaneg"] = "change",
    };

    private static readonly string[] Prose =
    [
        "please check the budget before the meeting tomorrow", "we finished the report this morning",
        "the customer wants the contract by Friday", "can we move the meeting to the office",
        "thanks for sending the agenda so quickly", "I will change the schedule because of the delivery",
        "bring your laptop to the office tomorrow", "the invoice is ready for the customer",
    ];

    private static readonly string[] Others =
    [
        "Hi Sarah,", "Morning all,", "Kind regards,", "Many thanks,", "Thanks,", "- check the budget", "- send the invoice",
        "1. book the office", "2. change the schedule", "see https://example.com/report", "it costs £12.50 at 10:30",
        "the \"final\" version (v2.4)", "ASAP please 🙂",
    ];

    /// <summary>Editors that type these keys alike. GA_RT_EDITORS narrows them, as for the real-typing test.</summary>
    public static TheoryData<string> Editors()
    {
        string[] all = ["wpf", "winforms", "textarea", "contenteditable", "prosemirror", "lexical", "ckeditor", "quill", "tinymce", "slate", "intercom", "tiptap", "email", "teams"];
        var only = Environment.GetEnvironmentVariable("GA_RT_EDITORS")?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var data = new TheoryData<string>();
        foreach (var e in only is { Length: > 0 } ? all.Intersect(only) : all) data.Add(e);
        return data;
    }

    private sealed class Tok(string clean, bool word)
    {
        public string Clean = clean, Noisy = clean;
        public readonly bool Word = word;
        public bool LineStart;
        public IEnumerable<string> Forms()
        {
            yield return Clean;
            if (Noisy != Clean) yield return Noisy;
            if (Word && LineStart) { yield return Cap(Clean); yield return Cap(Noisy); }
        }
    }

    private static string Cap(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    private static List<Tok> Tokens(string text)
    {
        var list = new List<Tok>();
        foreach (Match m in Regex.Matches(text, @"(?<sp> +)|(?<w>[A-Za-z]+(?:'[A-Za-z]+)?)|(?<o>\S)"))
            list.Add(new Tok(m.Value, m.Groups["w"].Success));
        var first = list.FirstOrDefault(t => t.Word);
        if (first is not null) first.LineStart = true;
        return list;
    }

    [Theory]
    [MemberData(nameof(Editors))]
    public async Task R4_6_D208_EditingWhileTypingNeverDamagesTheText(string editor)
    {
        Desk.RequireIdle();
        int seed = 1 + (int.TryParse(Environment.GetEnvironmentVariable("GA_RT_SEED"), out int s) ? s : 0);
        var rnd = new Random(seed * 101 + editor.Length);
        bool plain = editor is "wpf" or "winforms" or "textarea";   // rich editors turn "- " and "1. " into their own lists
        var clean2typo = Typos.ToDictionary(k => k.Value, k => k.Key);
        string Model(string context) => Regex.Replace(context, @"[A-Za-z]+", m => Typos.TryGetValue(m.Value, out var g) ? g : m.Value);
        using var llm = new MockLlm(Model);
        using var app = new AppUnderTest(llm, label: $"editing-{editor}");

        // The plan: lines, typos in some words; the model of what the field should end up showing.
        var lines = new List<List<Tok>>();
        for (int i = 0; i < 6; i++)
        {
            var pool = plain || rnd.Next(2) == 0 ? (rnd.Next(3) == 0 ? Others : Prose) : Prose;
            var toks = Tokens(pool[rnd.Next(pool.Length)]);
            foreach (var t in toks) if (t.Word && clean2typo.TryGetValue(t.Clean, out var typo) && rnd.Next(2) == 0) t.Noisy = typo;
            lines.Add(toks);
        }

        var ops = new StringBuilder();
        Func<string> read;
        IDisposable? box = null;
        (Microsoft.Playwright.IBrowser B, Microsoft.Playwright.IPage P, Microsoft.Playwright.IPlaywright W)? web = null;
        if (editor == "wpf") { var w = new DesktopTests.WpfBox(); box = w; read = () => w.Text; }
        else if (editor == "winforms") { var w = AppEditors.Open("winforms", "editing"); box = w; read = w.Read; }
        else if (editor == "teams") { var w = new WebViewBox("ckeditor"); box = w; read = () => w.Text; }
        else
        {
            var (b, p, pw) = await BrowserTests.Open(editor);
            web = (b, p, pw);
            read = () => p.EvaluateAsync<string>(RealTypingTests.ShownText).GetAwaiter().GetResult();
        }
        try
        {
            for (int i = 0; i < lines.Count; i++)
            {
                var line = lines[i];
                TypeText(string.Concat(line.Select(t => t.Noisy)), rnd);
                ops.Append(string.Concat(line.Select(t => t.Noisy)));
                bool prose = line.All(t => !t.Word ? t.Clean == " " : true);
                int a = rnd.Next(6);
                if (a == 0 && prose && line.Count(t => t.Word) >= 3)
                {
                    // Home, then Ctrl+Right k times: the caret at the start of word k+1, where a word and a space go in.
                    int k = 1 + rnd.Next(line.Count(t => t.Word) - 1);
                    string add = new[] { "really", "also", "now", "just" }[rnd.Next(4)];
                    Keys(0x24); for (int j = 0; j < k; j++) Keys(0x11, 0x27);
                    TypeText(add + " ", rnd);
                    Keys(0x23);   // End: back to where the user was
                    int at = IndexOfWord(line, k);
                    line.InsertRange(at, [new Tok(add, true), new Tok(" ", false)]);
                    ops.Append($"<insert {add} before word {k + 1}>");
                }
                else if (a == 1 && line.Count > 0 && line[^1].Word && !line[^1].LineStart)
                {
                    // Ctrl+Shift+Left selects the last word; another one is typed over it.
                    string rep = new[] { "today", "soon", "later", "again" }[rnd.Next(4)];
                    Keys(0x11, 0x10, 0x25);
                    TypeText(rep, rnd);
                    line[^1] = new Tok(rep, true);
                    ops.Append($"<overtype {rep}>");
                }
                else if (a == 2 && line.Count > 0 && line[^1].Word && !line[^1].LineStart)
                {
                    // Ctrl+Backspace takes the last word back; it is typed again, right this time.
                    string again = line[^1].Clean;
                    Keys(0x11, 0x08);
                    TypeText(again, rnd);
                    line[^1] = new Tok(again, true);
                    ops.Append("<ctrl-bksp>");
                }
                else if (a == 3)
                {
                    // A paste at the end (someone else's words: the app may leave them or fix them).
                    string paste = " and the agenda";
                    SetClipboard(paste);
                    Keys(0x11, 0x56);
                    line.AddRange(Tokens(paste).Select(t => { t.LineStart = false; return t; }));
                    ops.Append("<paste>");
                }
                if (rnd.Next(3) == 0) Thread.Sleep(1800 + rnd.Next(1500));   // a pause: fixes land
                if (i < lines.Count - 1) { Keys(0x0D); ops.Append('⏎'); }
            }
            Thread.Sleep(9000);   // the user stops: everything waiting gets its turn

            string text = Normalise(read());
            var shown = text.Split('\n').Select(l => l.TrimEnd()).Where(l => l.Length > 0).ToList();
            var problems = new List<string>();
            int need = 0, fixd = 0;
            if (shown.Count != lines.Count) problems.Add($"{shown.Count} lines instead of {lines.Count}");
            for (int i = 0; i < Math.Min(shown.Count, lines.Count); i++)
            {
                string l = shown[i];
                int p = 0;
                foreach (var t in lines[i])
                {
                    string? hit = t.Forms().Distinct().OrderByDescending(f => f.Length).FirstOrDefault(f => p + f.Length <= l.Length
                        && string.CompareOrdinal(l, p, f, 0, f.Length) == 0 && (!t.Word || p + f.Length == l.Length || !char.IsLetter(l[p + f.Length])));
                    if (hit is null) { problems.Add($"line {i + 1}: expected \"{string.Join("\" or \"", t.Forms().Distinct())}\" at \"{l[p..]}\""); break; }
                    if (t.Word && t.Noisy != t.Clean) { need++; if (string.Equals(hit, t.Clean, StringComparison.OrdinalIgnoreCase)) fixd++; }
                    p += hit.Length;
                }
                if (problems.Count == 0 && p < l.Length) problems.Add($"line {i + 1}: \"{l[p..]}\" more than typed");
            }
            Report(editor, need, fixd, problems.Count);
            Assert.True(problems.Count == 0, $"{editor}: {string.Join(" | ", problems.Take(3))}\n  ops: {ops}\n  field: {text.Replace("\n", "⏎")}\n  {app.Diagnostics()}");
        }
        finally
        {
            box?.Dispose();
            if (web is { } wb) { await wb.B.CloseAsync(); wb.W.Dispose(); }
        }
    }

    private static int IndexOfWord(List<Tok> line, int k)
    {
        int n = 0;
        for (int i = 0; i < line.Count; i++) if (line[i].Word && n++ == k) return i;
        return line.Count;
    }

    private static string Normalise(string s) => s.Replace("\r\n", "\n").Replace('\r', '\n').Replace('\u00A0', ' ')
        .Replace("﻿", "").Replace("​", "").Replace('’', '\'').Replace('‘', '\'').Replace('“', '"').Replace('”', '"');

    private static void Report(string editor, int need, int fixd, int problems)
    {
        string dir = Path.Combine(Desk.Repo, "artifacts", "editing");
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, "summary.md");
        if (!File.Exists(path)) File.WriteAllText(path, "| editor | fixed | damage |\n|---|---|---|\n");
        File.AppendAllText(path, $"| {editor} | {fixd}/{need} | {problems} |\n");
    }

    // ---- keys ---------------------------------------------------------------------------------------------------

    [DllImport("user32.dll")] private static extern nint GetKeyboardLayout(uint thread);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern short VkKeyScanExW(char ch, nint hkl);

    /// <summary>Real key presses, 45-140 ms apart, Shift for capitals and symbols; characters with no key as text.</summary>
    private static void TypeText(string s, Random rnd)
    {
        nint hkl = GetKeyboardLayout(0);
        foreach (char c in s)
        {
            short scan = VkKeyScanExW(c, hkl);
            int mods = scan >> 8;
            if (scan == -1 || (mods & ~1) != 0) new GlobalAutocorrect.Windows.Write.SendInputWriter(0).Type(c.ToString());
            else
            {
                ushort vk = (ushort)(scan & 0xFF);
                if ((mods & 1) != 0) Desk.Key1(0x10, up: false);
                Desk.Key1(vk, up: false); Thread.Sleep(rnd.Next(15, 40)); Desk.Key1(vk, up: true);
                if ((mods & 1) != 0) Desk.Key1(0x10, up: true);
            }
            Thread.Sleep(rnd.Next(45, 140));
        }
    }

    private static void Keys(params ushort[] vks) { Desk.Keys(vks); Thread.Sleep(120); }

    private static void SetClipboard(string text)
    {
        var t = new Thread(() => { for (int i = 0; i < 5; i++) { try { System.Windows.Clipboard.SetText(text); return; } catch (COMException) { Thread.Sleep(100); } } });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
    }
}
