using System.Diagnostics;
using GlobalAutocorrect.E2E.Support;
using Microsoft.Playwright;
using Xunit;
using static GlobalAutocorrect.Windows.Native.NativeMethods;

namespace GlobalAutocorrect.E2E;

/// <summary>
/// D216 (user report 2026-12-03/04, Intercom in Edge: "I click on tab to autocomplete... then I put a period, and there's a
/// space before the period, and then I start a new line... it just kind of freezes and sticks up. That whole process needs
/// to be a lot slicker"; "This is the kind of thing that should be part of the stress test"). The user's own sequence in
/// Intercom's boxes: a line with a typo, a phrase completed with Tab, a full stop straight after, Enter, typing on. The
/// full stop takes the completion's space back (D55), the typo is fixed, nothing typed is lost or delayed.
/// </summary>
[Collection("screen")]
[Trait("Category", "E2E")]
// D147: the suggestion overlay is timing-sensitive on GitHub's runners (Tab arrived before it was armed on the email
// page): reported apart, never failing the gate. The logic is covered by TabCompletionSpaceTests; the sandbox runs it whole.
[Trait("Flaky", "yes")]
public sealed class TabFlowTests
{
    private static string Model(string s) => s.Replace("gretae", "great");

    [Theory]
    [InlineData("tiptap")]
    [InlineData("intercom")]
    [InlineData("email")]
    public async Task R7_4_D216_TabThenFullStopThenEnterInIntercom(string page)
    {
        Desk.RequireIdle();
        using var llm = new MockLlm(Model);
        using var app = new AppUnderTest(llm, prediction: true, label: $"tabflow-{page}", seed: PhraseTests.LearnedPhrase);
        var (browser, p, pw) = await BrowserTests.Open(page);
        try
        {
            Desk.Type("Have a gretae weekend. Thanks, let me know ");
            Assert.True(Desk.WaitUntil(() => Screen.Overlays(app.ProcessId).Any(), 6000), $"{page}: no suggestion appeared; {app.Diagnostics()}");
            Thread.Sleep(150);
            Desk.Keys(VK_TAB);
            string want1 = "Have a great weekend. Thanks, let me know if you have any questions";
            Assert.True(await Until(p, t => t.Replace("gretae", "great").StartsWith(want1, StringComparison.Ordinal), 4000),
                $"{page}: completion not typed: \"{await Text(p)}\"; {app.Diagnostics()}");
            // Straight on, as the user types: the full stop, Enter, the next line.
            var sw = Stopwatch.StartNew();
            Desk.Type(".", 60);
            Desk.Keys(VK_RETURN);   // a real Enter (Desk.Type's "\n" is Shift+Enter, D109)
            Desk.Type("Kind regards", 60);
            long typedMs = sw.ElapsedMilliseconds;
            string want = want1 + ".\nKind regards";
            bool done = await Until(p, t => t == want, 6000);
            long settledMs = sw.ElapsedMilliseconds;
            string got = await Text(p);
            Assert.True(done, $"{page}: got \"{got}\" (want \"{want}\"); {app.Diagnostics()}");
            // Nothing the user typed waits long behind the app (D154's hold of Enter is for a fix, a moment at most).
            Assert.True(settledMs - typedMs < 2500, $"{page}: the text settled {settledMs - typedMs} ms after the last key; {app.Diagnostics()}");
            Assert.Equal(0, app.Desyncs);
        }
        finally
        {
            await browser.CloseAsync();
            pw.Dispose();
        }
    }

    private static async Task<string> Text(IPage p) =>
        (await p.EvaluateAsync<string>("window.getText()")).Replace(' ', ' ').TrimEnd('\n');

    private static async Task<bool> Until(IPage p, Func<string, bool> ok, int ms)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < ms)
        {
            if (ok(await Text(p))) return true;
            await Task.Delay(100);
        }
        return ok(await Text(p));
    }
}
