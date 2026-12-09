using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using GlobalAutocorrect.E2E.Support;
using Xunit;
using Path = System.IO.Path;

namespace GlobalAutocorrect.E2E;

/// <summary>
/// D242 (user: "typing is still stuck and slow to see the letter that I type ... this app should be completely invisible
/// to normal typing performance"; "find a way to test performance, lag, etc in the testing environment too and bake this
/// into your stress testing"). The other screen tests judge the app by its own clock (how late keys reached its hook, how
/// long it held them). This judges it as the user does, from outside: the time from each key being sent to the letter
/// showing in the field, typed at a person's pace into a desktop box and a browser box, first without the app and then
/// with it (suggestions on, English and Spanish loaded), on a quiet PC and again on one kept busy (<see cref="BusyPc"/>,
/// as the user's is with the model running). The text needs no fixes, so everything the app adds is overhead. What it
/// adds must be too small to notice. Results go to artifacts/realtyping/invisible.md.
/// </summary>
[Trait("Category", "E2E")]
[Collection("screen")]
public sealed class InvisibleTests
{
    // Correct text (nothing to fix), with capitals and marks typed with Shift, a line break, and a Spanish line written
    // without accents, as the user types it.
    private static readonly string[] Lines =
    [
        "Hi Sarah, thanks for the quick reply. I had a look at the agenda and we could move the budget review to Monday morning.",
        "Hola Marta, nos vemos en la oficina el martes para hablar del proyecto.",
        "Let me know if that works for the team, and I will send the new plan over before lunch.",
    ];

    /// <summary>A key that took at least this long to show was one the user could feel (a frame or more behind, then some).</summary>
    private const double FeltMs = 50;

    [Theory]
    [InlineData("wpf")]
    [InlineData("textarea")]
    public async Task R10_2_D242_TheAppAddsNoLagYouCanFeelToTyping(string editor)
    {
        Desk.RequireIdle();
        int seed = int.TryParse(Environment.GetEnvironmentVariable("GA_RT_SEED"), out int s) ? s : 1;
        var results = new List<Block>();
        AppUnderTest? app = null;
        MockLlm? llm = null;
        try
        {
            if (editor == "wpf")
            {
                using var box = new DesktopTests.WpfBox();
                var clock = new WpfClock(box);
                results.Add(TypeBlock("without the app", busy: false, clock, seed));
                (llm, app) = StartApp(editor);
                box.Refocus();
                results.Add(TypeBlock("with the app", busy: false, clock, seed + 1));
                results.Add(TypeBlock("with the app, PC busy", busy: true, clock, seed + 2));
                Stop(ref app, ref llm);
                box.Refocus();
                results.Add(TypeBlock("without the app, PC busy", busy: true, clock, seed + 3));
            }
            else
            {
                var (browser, page, pw) = await BrowserTests.Open(editor);
                try
                {
                    var clock = new PageClock(page);
                    results.Add(TypeBlock("without the app", busy: false, clock, seed));
                    (llm, app) = StartApp(editor);
                    await clock.Refocus();
                    results.Add(TypeBlock("with the app", busy: false, clock, seed + 1));
                    results.Add(TypeBlock("with the app, PC busy", busy: true, clock, seed + 2));
                    Stop(ref app, ref llm);
                    await clock.Refocus();
                    results.Add(TypeBlock("without the app, PC busy", busy: true, clock, seed + 3));
                }
                finally
                {
                    await browser.CloseAsync();
                    pw.Dispose();
                }
            }
        }
        finally
        {
            Stop(ref app, ref llm);
        }

        Report(editor, results);
        var quiet = (Without: results[0], With: results[1]);
        var busy = (Without: results[3], With: results[2]);
        foreach (var b in results)
            Assert.True(b.Changed is null, $"{editor} {b.Name}: the field ended up \"{b.Changed}\": correct text was changed (D242)");
        Judge(editor, "quiet PC", quiet.Without, quiet.With, addedP50: 3, addedP95: 10, addedMax: 80);
        Judge(editor, "busy PC", busy.Without, busy.With, addedP50: 5, addedP95: 20, addedMax: 150);
    }

    /// <summary>
    /// D242's budgets: what the app may add to the typical key, the slowest 5 % and the slowest key, and to how many keys
    /// are slow enough to feel (<see cref="FeltMs"/>): one more in a hundred at most. From the first measured runs with
    /// room for the runners' noise; lower them as the app gets lighter.
    /// </summary>
    private static void Judge(string editor, string condition, Block without, Block with, double addedP50, double addedP95, double addedMax)
    {
        int feltAllowed = without.Felt + Math.Max(1, with.Keys / 100);
        string seen = $"{editor}, {condition}: without the app {without}; with it {with}";
        TestContext.Current.SendDiagnosticMessage(seen);
        Assert.True(with.P50 - without.P50 <= addedP50 && with.P95 - without.P95 <= addedP95 && with.Max - without.Max <= addedMax && with.Felt <= feltAllowed,
            $"{seen}. The app may add at most {addedP50} ms to the typical key, {addedP95} ms to the slowest 5 %, {addedMax} ms to the slowest key, " +
            $"and {feltAllowed - without.Felt} keys over {FeltMs} ms (D242: the app must be invisible to typing)");
    }

    // ---- the field's clock ----------------------------------------------------------------------------------------------

    /// <summary>Where the field says when its text changed, on the same clock as the keys sent.</summary>
    private interface IFieldClock
    {
        void Start();
        /// <summary>Each change since <see cref="Start"/>: when (ms, the field's clock) and the text's length.</summary>
        List<(double At, int Length)> Changes();
        /// <summary>The time now on the field's clock (ms).</summary>
        double Now();
        int LineBreakLength { get; }
        string Text();
    }

    private sealed class WpfClock(DesktopTests.WpfBox box) : IFieldClock
    {
        public void Start() => box.Changes = [];
        public List<(double At, int Length)> Changes()
        {
            var c = box.Changes!;
            lock (c) return c.Select(x => (x.At * 1000.0 / Stopwatch.Frequency, x.Length)).ToList();
        }
        public double Now() => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;
        public int LineBreakLength => 2;   // a WPF TextBox's Enter is "\r\n"
        public string Text() => box.Text.Replace("\r\n", "\n");
    }

    /// <summary>
    /// The browser's own record of each input event, in wall-clock milliseconds (performance.timeOrigin + now()); the keys'
    /// times are taken on the PC's precise wall clock. The two are lined up at the start of each block (the page asked for
    /// its time ten times, the quickest answer kept), and any error left is the same with and without the app.
    /// </summary>
    private sealed class PageClock(Microsoft.Playwright.IPage page) : IFieldClock
    {
        private double _offset;

        public void Start()
        {
            page.EvaluateAsync("() => { window.__ga = []; if (!window.__gaOn) { window.__gaOn = true; " +
                "document.addEventListener('input', e => window.__ga && window.__ga.push([performance.timeOrigin + performance.now(), window.getText().length]), true); } }").GetAwaiter().GetResult();
            double best = double.MaxValue;
            for (int i = 0; i < 10; i++)
            {
                double t0 = Now();
                double p = page.EvaluateAsync<double>("() => performance.timeOrigin + performance.now()").GetAwaiter().GetResult();
                double t1 = Now();
                if (t1 - t0 < best) { best = t1 - t0; _offset = p - (t0 + t1) / 2; }
            }
        }

        public List<(double At, int Length)> Changes() =>
            page.EvaluateAsync<double[][]>("() => window.__ga").GetAwaiter().GetResult().Select(x => (x[0] - _offset, (int)x[1])).ToList();
        public double Now() => DateTime.UtcNow.Ticks / 10_000.0 - DateTime.UnixEpoch.Ticks / 10_000.0;
        public int LineBreakLength => 1;
        public string Text() => page.EvaluateAsync<string>("() => window.getText()").GetAwaiter().GetResult();

        public async Task Refocus()
        {
            await page.BringToFrontAsync();
            await page.FocusAsync("#ed");
            await page.EvaluateAsync("() => { const e = document.getElementById('ed'); e.selectionStart = e.selectionEnd = e.value.length; }");
            await Task.Delay(500);
        }
    }

    // ---- typing and measuring -------------------------------------------------------------------------------------------

    /// <summary>One block of typing: each shown key's delay (ms) from being sent to showing.</summary>
    private sealed record Block(string Name, double[] Delays, int Lost, string? Changed)
    {
        public int Keys => Delays.Length;
        private double At(double q) => Delays.Length == 0 ? 0 : Delays[Math.Min(Delays.Length - 1, (int)(Delays.Length * q))];
        public double P50 => At(0.5);
        public double P95 => At(0.95);
        public double P99 => At(0.99);
        public double Max => Delays.Length == 0 ? 0 : Delays[^1];
        public int Felt => Delays.Count(d => d >= FeltMs) + Lost;
        public override string ToString() => $"{Keys} keys: typical {P50:F1} ms, slowest 5% {P95:F1}, 1% {P99:F1}, slowest {Max:F0}, {Felt} over {FeltMs:F0} ms";
    }

    [DllImport("user32.dll")] private static extern nint GetKeyboardLayout(uint thread);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern short VkKeyScanExW(char ch, nint hkl);

    private static Block TypeBlock(string name, bool busy, IFieldClock field, int seed)
    {
        var rnd = new Random(seed);
        nint hkl = GetKeyboardLayout(0);
        string before = field.Text();
        // Each key that shows: when it was sent (field clock) and the length the field has once it shows.
        var sent = new List<(double At, int Length)>();
        int length = field.Text().Length + (field.LineBreakLength - 1) * before.Count(c => c == '\n');
        var typed = new StringBuilder();
        using var load = busy ? new BusyPc() : null;
        if (busy) Thread.Sleep(1000);   // the load running before the first key
        field.Start();
        for (int l = 0; l < Lines.Length; l++)
        {
            string line = (before.Length > 0 || l > 0 ? "\n" : "") + Lines[l];
            foreach (char ch in line)
            {
                if (ch == '\n')
                {
                    length += field.LineBreakLength;
                    sent.Add((field.Now(), length));
                    Tap(0x0D, rnd);
                    Thread.Sleep(rnd.Next(250, 600));   // a moment at the line's end
                    typed.Append('\n');
                    continue;
                }
                short scan = VkKeyScanExW(ch, hkl);
                ushort vk = (ushort)(scan & 0xFF);
                bool shift = ((scan >> 8) & 1) != 0;
                if (shift) { Desk.Key1(0x10, up: false); Thread.Sleep(rnd.Next(20, 60)); }
                length++;
                sent.Add((field.Now(), length));
                Desk.Key1(vk, up: false);
                Thread.Sleep(rnd.Next(20, 60));
                Desk.Key1(vk, up: true);
                if (shift) { Thread.Sleep(rnd.Next(5, 40)); Desk.Key1(0x10, up: true); }
                typed.Append(ch);
                Thread.Sleep(rnd.Next(40, 150));   // about 60-80 words a minute, unevenly, as people type
                if (ch == ' ' && rnd.Next(8) == 0) Thread.Sleep(rnd.Next(200, 700));   // a short think
            }
        }
        Thread.Sleep(1500);   // the last keys shown
        var changes = field.Changes();
        var delays = new List<double>();
        int lost = 0, c = 0;
        foreach (var (at, len) in sent)
        {
            while (c < changes.Count && changes[c].Length < len) c++;
            if (c == changes.Count) { lost++; continue; }   // never showed as expected: counted as felt
            delays.Add(Math.Max(0, changes[c].At - at));
        }
        delays.Sort();
        string now = field.Text();
        string expected = before + typed;
        return new Block(name, [.. delays], lost, now.TrimEnd() == expected.TrimEnd() ? null : now);
    }

    private static void Tap(ushort vk, Random rnd)
    {
        Desk.Key1(vk, up: false);
        Thread.Sleep(rnd.Next(20, 60));
        Desk.Key1(vk, up: true);
    }

    private static (MockLlm, AppUnderTest) StartApp(string editor)
    {
        var llm = new MockLlm(s => s);   // the text needs no fixes: the model gives it back as it is
        var app = new AppUnderTest(llm, prediction: true, label: $"invisible-{editor}");
        // Settled, as the app is long before the user types (it starts with Windows): the dictionaries loaded, and the
        // Spanish suggester this user added built at the first quiet moment (D244), the first collections done.
        string log = Path.Combine(app.DataDir, "diagnostics.log");
        Desk.WaitUntil(() => Shared(log).Contains("suggester: loaded", StringComparison.Ordinal), 30_000);
        Thread.Sleep(3000);
        return (llm, app);
    }

    private static string Shared(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var r = new StreamReader(fs);
            return r.ReadToEnd();
        }
        catch (IOException) { return ""; }
    }

    private static void Stop(ref AppUnderTest? app, ref MockLlm? llm)
    {
        app?.Dispose();
        llm?.Dispose();
        (app, llm) = (null, null);
    }

    private static void Report(string editor, List<Block> results)
    {
        string dir = Path.Combine(Desk.Repo, "artifacts", "realtyping");
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, "invisible.md");
        if (!File.Exists(path))
            File.WriteAllText(path, "| editor | typed | keys | typical ms | slowest 5% | slowest 1% | slowest | over 50 ms |\n|---|---|---|---|---|---|---|---|\n");
        foreach (var b in results)
            File.AppendAllText(path, $"| {editor} | {b.Name} | {b.Keys} | {b.P50:F1} | {b.P95:F1} | {b.P99:F1} | {b.Max:F0} | {b.Felt} |\n");
    }
}
