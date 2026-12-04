using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using FlaUI.UIA3;
using GlobalAutocorrect.E2E.Support;
using GlobalAutocorrect.Windows.Write;
using Xunit;
using Path = System.IO.Path;

namespace GlobalAutocorrect.E2E;

/// <summary>
/// D104 (0.2, 4.1, 4.6.c–d, 11.3; user: "I want a programme that works according to spec"). The other screen tests type
/// one sentence, stop, and check. Real use is different: the user types on without stopping, with real Shift presses for
/// capitals and symbols, line after line, while fixes for earlier words go in behind the caret. Every delivery bug the
/// user found (D98–D101) happened only like that. This test types four tuning-set messages (6.1: never the holdout) that
/// way into each editor named in 4.1, with a model stand-in that gives the right answer for every word, so what is
/// measured is delivery alone: each word must end up either fixed or as typed, never damaged, with no desync.
/// Results go to artifacts/realtyping/summary.md.
/// </summary>
[Trait("Category", "E2E")]
[Collection("screen")]
public sealed class RealTypingTests
{
    /// <summary>The messages typed, and the right answer for each noisy word in them (the model stand-in's whole knowledge).</summary>
    private sealed record Script(IReadOnlyList<(string Noisy, string Clean)> Lines, IReadOnlyDictionary<string, string> Fixes)
    {
        /// <summary>D195: line breaks inside a message after each line (Shift+Enter, as in a chat box); 0: the message ends (Enter).</summary>
        public IReadOnlyList<int> InnerBreaks { get; init; } = [];
    }

    /// <summary>
    /// D195 (GA_RT_SHAPES=1): the generated messages (data/eval/shapes.jsonl): emails with a greeting line, paragraphs and a
    /// sign-off, chat bursts, lists, one-line replies. Each of a message's lines is scored on its own; the breaks inside a
    /// message are typed with Shift+Enter.
    /// </summary>
    private static readonly bool ShapesSet = Environment.GetEnvironmentVariable("GA_RT_SHAPES") == "1";

    /// <summary>
    /// D130 (GA_RT_VARIED=1, the stress runs): each seed types its own messages, 3–6 of them, picked at random from the
    /// tuning set (never the holdout, 6.1), so every run covers different words, lengths and kinds of typo. Without it,
    /// the same four messages every run, as before.
    /// </summary>
    private static readonly bool Varied = Environment.GetEnvironmentVariable("GA_RT_VARIED") == "1";

    /// <summary>
    /// D130 (GA_RT_ADVERSARY=1): a model stand-in that misbehaves now and then, the way real models do: a word or the whole
    /// answer in capitals, a word repeated or dropped, a "?" or "!" added, two words swapped, a word added. None of it may
    /// reach the field; the score counts any of it that does as damage.
    /// </summary>
    private static readonly bool Adversary = Environment.GetEnvironmentVariable("GA_RT_ADVERSARY") == "1";

    private static readonly Dictionary<int, Script> Scripts = [];

    private static Script ScriptFor(int seed)
    {
        lock (Scripts) return Scripts.TryGetValue(seed, out var s) ? s : Scripts[seed] = Pick(Varied ? seed : 0);
    }

    /// <summary>
    /// Tuning-set messages with typos and the same number of words before and after (so each word can be checked in place),
    /// 60–150 characters, and no word that is a typo in one message and correct in another. D183: and no chain, a typo's
    /// correction being another message's typo ("aor"→"or" with "or"→"for"): the stand-in fixed "aor" to "or", then the
    /// next request turned that "or" into "for", which scored as damage in every editor (stress runs 67, 69). Seed 0: the
    /// first four, every run; otherwise 3–6 chosen at random by the seed (D130).
    /// </summary>
    internal static IReadOnlyDictionary<string, string> FixesFor(int seed) => Pick(seed).Fixes;

    private static Script Pick(int seed)
    {
        var rnd = new Random(seed);
        int want = seed == 0 ? 4 : rnd.Next(3, 7);
        var source = File.ReadLines(Path.Combine(Desk.Repo, "data", "eval", ShapesSet ? "shapes.jsonl" : "tuning.jsonl")).ToList();
        var breaks = new List<int>();
        if (seed != 0) source = source.OrderBy(_ => rnd.Next()).ToList();
        var lines = new List<(string, string)>();
        int messages = 0;
        var fixes = new Dictionary<string, string>(StringComparer.Ordinal);
        var correct = new HashSet<string>(StringComparer.Ordinal);
        var targets = new HashSet<string>(StringComparer.Ordinal);   // D183: every correction so far
        foreach (var json in source)
        {
            using var doc = JsonDocument.Parse(json);
            string noisyAll = doc.RootElement.GetProperty("noisy").GetString()!, cleanAll = doc.RootElement.GetProperty("clean").GetString()!;
            string[] nl = noisyAll.Split('\n'), cl = cleanAll.Split('\n');
            if (noisyAll == cleanAll || nl.Length != cl.Length || noisyAll.Length < (ShapesSet ? 8 : 60) || noisyAll.Length > (ShapesSet ? 420 : 150)) continue;
            // Only typos inside words (or a space moved by one), so each typed word lines up with the word it should be:
            // "att end training day n" has the right word count for "attend the training day in" but doesn't line up.
            var ops = doc.RootElement.GetProperty("ops").EnumerateArray().Select(o => o.GetString()).ToList();
            if (ops.Any(o => o is not ("neighbour" or "double" or "swap" or "drop" or "misplace" or "apostrophe" or "lowercase")
                             && !(ShapesSet && o is "insert" or "triple" or "short-word"))) continue;
            // The message's non-empty lines, each with the breaks typed after it (D195).
            var msg = new List<(string N, string C, int After)>();
            for (int k = 0; k < nl.Length; k++)
            {
                if (cl[k].Length == 0) { if (msg.Count > 0) msg[^1] = msg[^1] with { After = msg[^1].After + 1 }; continue; }
                msg.Add((nl[k], cl[k], k < nl.Length - 1 ? 1 : 0));
            }
            if (msg.Count == 0 || msg.Any(m => m.N.Length == 0)) continue;
            var mine = new Dictionary<string, string>(StringComparer.Ordinal);
            var mineCorrect = new List<string>();
            bool clash = false;
            foreach (var (noisy, clean, _) in msg)
            {
                string[] n = noisy.Split(' '), c = clean.Split(' ');
                if (n.Length != c.Length || n.Any(w => w.Length == 0) || n.Zip(c).Any(p => p.First != p.Second && Distance(p.First, p.Second) > 2)) { clash = true; break; }
                for (int i = 0; i < n.Length && !clash; i++)
                {
                    if (n[i] == c[i]) clash = fixes.ContainsKey(n[i]) || mine.ContainsKey(n[i]);
                    else clash = correct.Contains(n[i]) || mineCorrect.Contains(n[i]) || (fixes.TryGetValue(n[i], out var f) && f != c[i]) || (mine.TryGetValue(n[i], out var m) && m != c[i])
                        // D183: no chains: this correction isn't a typo elsewhere, and this typo isn't a correction elsewhere.
                        || fixes.ContainsKey(c[i]) || mine.ContainsKey(c[i]) || targets.Contains(n[i]) || mine.ContainsValue(n[i]);
                    if (!clash && n[i] != c[i]) mine[n[i]] = c[i];
                    if (!clash && n[i] == c[i]) mineCorrect.Add(n[i]);
                }
                if (clash) break;
            }
            if (clash || mine.Count < (ShapesSet ? 1 : 2)) continue;
            foreach (var (k, v) in mine) fixes[k] = v;
            targets.UnionWith(mine.Values);
            correct.UnionWith(mineCorrect);
            foreach (var (noisy, clean, after) in msg) { lines.Add((noisy, clean)); breaks.Add(after); }
            messages++;
            if (messages == want) break;
        }
        Assert.Equal(want, messages);
        return new Script(lines, fixes) { InnerBreaks = breaks };
    }

    /// <summary>D130: now and then (about one answer in three), one of the ways real models go wrong.</summary>
    private sealed class Misbehaviour(int seed)
    {
        private readonly Random _rnd = new(seed * 31 + 7);
        private readonly Lock _lock = new();
        public int Applied;

        public string Apply(string answer)
        {
            lock (_lock)
            {
                var words = answer.Split(' ').ToList();
                if (words.Count < 3 || _rnd.Next(3) != 0) return answer;
                int i = _rnd.Next(words.Count - 1);
                // 4.5.b lets the model add or drop a function word ("the", "to"): only longer words are dropped or swapped.
                bool content = words[i].Count(char.IsLetter) >= 5 && words[i + 1].Count(char.IsLetter) >= 5;
                if (words[i].Contains('\n') || words[i + 1].Contains('\n')) return answer;
                Applied++;
                switch (_rnd.Next(8))
                {
                    case 0: return answer.ToUpperInvariant();                       // all capitals
                    case 1: words[i] = words[i].ToUpperInvariant(); break;          // one word in capitals
                    case 2: words.Insert(i, words[i]); break;                       // a word repeated
                    case 3 when content: words.RemoveAt(i); break;                  // a word dropped
                    case 4: words[i] += "?"; break;                                 // a question mark from nowhere
                    case 5: words[i] += "!"; break;                                 // an exclamation mark from nowhere
                    case 6 when content: (words[i], words[i + 1]) = (words[i + 1], words[i]); break;   // two words swapped
                    case 3 or 6: words[i] = words[i].ToUpperInvariant(); break;     // (short words: capitals instead)
                    default: words.Insert(i, "really"); break;                      // a word added
                }
                return string.Join(' ', words);
            }
        }
    }

    /// <summary>Levenshtein distance, case-insensitive (capitals are a fix of their own, not a misalignment).</summary>
    private static int Distance(string a, string b)
    {
        a = a.ToLowerInvariant(); b = b.ToLowerInvariant();
        var d = new int[a.Length + 1, b.Length + 1];
        for (int i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (int j = 0; j <= b.Length; j++) d[0, j] = j;
        for (int i = 1; i <= a.Length; i++)
            for (int j = 1; j <= b.Length; j++)
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
        return d[a.Length, b.Length];
    }

    /// <summary>The model stand-in: every word it knows the answer for is fixed, the rest kept, spacing and lines as sent.</summary>
    private static string Oracle(Script script, string text)
    {
        var fixes = script.Fixes;
        var sb = new StringBuilder(text.Length);
        int i = 0;
        while (i < text.Length)
        {
            if (text[i] is ' ' or '\n' or '\r') { sb.Append(text[i++]); continue; }
            int j = i;
            while (j < text.Length && text[j] is not (' ' or '\n' or '\r')) j++;
            string word = text[i..j];
            sb.Append(fixes.TryGetValue(word, out var f) ? f : word);
            i = j;
        }
        return sb.ToString();
    }

    /// <summary>
    /// Every editor in 4.1, or (D108) only those in GA_RT_EDITORS, comma-separated, each run GA_RT_REPEAT times: a run
    /// is named "lexical-2", so its logs are kept apart.
    /// </summary>
    public static TheoryData<string> Editors
    {
        get
        {
            string[] all = ["notepad", "wpf", "winforms", "textarea", "contenteditable", "prosemirror", "lexical", "ckeditor", "quill", "tinymce", "slate", "intercom", "tiptap", "email", "chat", "teams"];   // D126: "teams": CKEditor in WebView2, as new Teams   // D113: Intercom and Claude/ChatGPT stand-ins; D122: Intercom email, signature below
            var only = Environment.GetEnvironmentVariable("GA_RT_EDITORS")?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            int repeat = int.TryParse(Environment.GetEnvironmentVariable("GA_RT_REPEAT"), out int r) && r > 1 ? r : 1;
            var data = new TheoryData<string>();
            foreach (var e in only is { Length: > 0 } ? only : all)
                for (int i = 1; i <= repeat; i++) data.Add(repeat > 1 ? $"{e}-{i}" : e);
            return data;
        }
    }

    [Theory]
    [MemberData(nameof(Editors))]
    public async Task R4_1_D104_TypingOnWithoutStoppingEveryFixLandsAndNothingIsDamaged(string run)
    {
        Desk.RequireIdle();
        string editor = run.Contains('-') && int.TryParse(run[(run.LastIndexOf('-') + 1)..], out _) ? run[..run.LastIndexOf('-')] : run;
        // D126: each repeat of an editor is typed with its own seed, so a nightly run of several repeats covers many rhythms.
        int seed = (run.Contains('-') && int.TryParse(run[(run.LastIndexOf('-') + 1)..], out int n) ? n : 1)
                   + (int.TryParse(Environment.GetEnvironmentVariable("GA_RT_SEED"), out int slot) ? slot * 100 : 0);   // nightly: each slot its own
        var script = ScriptFor(seed);
        var misbehave = new Misbehaviour(seed);
        using var llm = new MockLlm(t => Adversary ? misbehave.Apply(Oracle(script, t)) : Oracle(script, t));
        using var app = new AppUnderTest(llm, label: $"realtyping-{run}");
        // D206: the app at rest (started, nobody typing), then watched for the whole run: never the window in front, never
        // a window that could take the focus; its CPU and memory recorded.
        double startCpu = Support.AppWatch.IdleCpuShare(app.ProcessId, 3000);
        using var watch = new Support.AppWatch(app.ProcessId);
        TestContext.Current.SendDiagnosticMessage($"{run}: seed {seed}, {script.Lines.Count} messages{(Adversary ? ", misbehaving model" : "")}");
        string text;
        if (editor == "teams")
        {
            using var box = new WebViewBox("ckeditor");
            TypeLikeAPerson(script, seed);
            text = Settle(() => box.Text);
        }
        else if (Support.AppEditors.Handles(editor))
        {
            // D198: the apps installed in the sandbox (Firefox, VS Code, Notepad++, Obsidian, LibreOffice) and WinForms boxes.
            using var box = Support.AppEditors.Open(editor, run);
            TypeLikeAPerson(script, seed);
            if (box.LiveRead) text = Settle(box.Read);
            else
            {
                Thread.Sleep(8000);   // read once, after the fixes: a select-all mid-fix would be the test's own damage
                text = box.Read();
            }
        }
        else if (editor == "wpf")
        {
            using var box = new DesktopTests.WpfBox();
            TypeLikeAPerson(script, seed);
            text = Settle(() => box.Text);
        }
        else if (editor == "notepad")
        {
            // Windows Sandbox has no Notepad; the WPF box stands in for a plain desktop field there.
            if (!File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "notepad.exe"))) Assert.Skip("No Notepad here (Windows Sandbox).");
            using var uia = new UIA3Automation();
            var (_, doc, close) = DesktopTests.OpenNotepad(uia);
            try
            {
                TypeLikeAPerson(script, seed);
                text = Settle(() => DesktopTests.Text(doc));
            }
            finally { close(); }
        }
        else
        {
            var (browser, page, pw) = await BrowserTests.Open(editor);
            try
            {
                TypeLikeAPerson(script, seed, shiftBreaks: editor is "chat");   // Intercom: Enter is a new paragraph
                text = Settle(() => page.EvaluateAsync<string>(ShownText).GetAwaiter().GetResult());
            }
            finally
            {
                await browser.CloseAsync();
                pw.Dispose();
            }
        }

        long desyncs = app.Desyncs;   // 11.3.d: before the text
        var score = Score(script, text);
        string verifyFails = VerifyFailures(app);
        double typingCpu = watch.CpuShare();
        // At rest, once the typing is done. D213: 2 s after the editor closed first: closing it moves the focus, and the app
        // reading the window that now has it is not rest (GitHub's runners: 5.2% straight after LibreOffice closed).
        Thread.Sleep(2000);
        double idleCpu = Support.AppWatch.IdleCpuShare(app.ProcessId, 3000);
        watch.Dispose();
        string windows;
        lock (watch.Windows) windows = string.Join(", ", watch.Windows);
        Report(run, score, desyncs, verifyFails, idleCpu, typingCpu, watch.PeakPrivateMb, watch.FocusTaken, windows);
        // D109: CKEditor must be retyped, so fixes on an earlier line are skipped there by design (a miss, never damage).
        // D117: in the chat box Enter sends the message, so a fix that wasn't in before it was sent can't be made (a miss).
        // D130: a misbehaving model's whole answer is often refused (more than half the words changed, 4.5.d), fixes with it.
        // D201: where the brain keeps fixes on the caret's own line (Firefox's rich editors, Obsidian), a fix for the line
        // above is refused on purpose: a miss, never damage. D199: where the app can't read the field (Firefox's ProseMirror
        // and Lexical, LibreOffice), it must leave it alone: only damage counts.
        // D213: the generated messages (GA_RT_SHAPES) are mostly short lines, so in those editors most fixes are for a line
        // above by the time the pause comes (GitHub's Firefox run: 7 of 12): three quarters may be missed, damage never.
        bool leftAlone = editor is "firefox-prosemirror" or "firefox-lexical" or "libreoffice";
        bool sameLine = editor is "firefox" or "firefox-contenteditable" or "obsidian";
        int allowedMisses = Adversary || leftAlone || (ShapesSet && editor is "chat") ? score.NeedFix : sameLine ? (ShapesSet ? score.NeedFix * 3 / 4 : score.NeedFix / 2) : editor is "chat" ? score.NeedFix / 2 : score.NeedFix / 20;   // D195: the generated chat messages are a line or two, sent on Enter before a fix can arrive (D117): only damage counts   // D158: a misbehaving model counts only damage, in the chat box too (its check came first)   // D141: with a misbehaving model only damage counts: refusing its answers is the point   // D125: CKEditor (Teams) is placed now, no longer retyped
        Assert.True(watch.FocusTaken == 0 && windows.Length == 0, $"{editor}: the app took the focus ({watch.FocusTaken} samples) or showed a window [{windows}] (D206)");
        // D206: budgets, from the first measured run (sandbox: typing 3-4% of a core, at rest about 1%, 200 MB), with room
        // for slower machines: a change that makes the app heavier fails here.
        // D213: at rest, 3% or 3 points above the app's own reading before typing, whichever is more. GitHub's runners read
        // up to 5.7% before a key was typed (Firefox's Lexical page): the machine, not the app. Work left running after the
        // typing still fails (6.2% against 1.6% at start, the look-back fixed in D213).
        double idleBudget = Math.Max(0.03, startCpu + 0.03);
        Assert.True(typingCpu < 0.15 && idleCpu < idleBudget && watch.PeakPrivateMb < 400, $"{editor}: CPU while typing {typingCpu:P1} (budget 15%), at rest {idleCpu:P1} ({idleBudget:P1}), peak memory {watch.PeakPrivateMb} MB (400) (D206); at start {startCpu:P1}");
        Assert.True(desyncs == 0 && score.Damaged.Count == 0 && score.Missed <= allowedMisses,
            $"{editor}: fixed {score.Fixed}/{score.NeedFix}, missed {score.Missed}, damaged {score.Damaged.Count} " +
            $"[{string.Join("; ", score.Damaged)}], missed words [{string.Join("; ", score.MissedWords)}], desyncs {desyncs}, verify failures {verifyFails}; {app.Diagnostics()}");
    }

    /// <summary>
    /// The text as the editor shows it, line breaks included. Some pages' getText() joins paragraphs with nothing between
    /// them (ProseMirror's textContent), which made four lines read as one.
    /// </summary>
    internal const string ShownText = """
        () => {
          if (window.sent) return window.getText();   // D113: chat: the messages sent, then the box
          if (document.querySelector('#ed_ifr')) return window.getText();   // TinyMCE first: it hides an empty textarea
          const t = document.querySelector('textarea'); if (t) return t.value;
          const e = document.querySelector('.ProseMirror, .ck-editor__editable, .ql-editor, [data-slate-editor], [contenteditable=true]');
          return e ? e.innerText : window.getText();
        }
        """;

    private sealed record Result(int NeedFix, int Fixed, int Missed, List<string> Damaged)
    {
        /// <summary>D143: which words were left as typed, so a run with misses says which.</summary>
        public List<string> MissedWords { get; } = [];
    }

    /// <summary>
    /// Each line against its message, word by word: the right answer (fixed), as typed (missed, when it needed a fix), or
    /// anything else (damaged: a fix landed in the wrong place, letters lost or doubled, a line joined or split).
    /// </summary>
    private static Result Score(Script script, string text)
    {
        // An editor's own smart quotes (ProseMirror turns ' into ’) are the editor's doing, not damage.
        // D195: invisible characters aside: Slate fills a blank line with U+FEFF, which counted as a line of text.
        var got = text.Replace('\uFEFF'.ToString(), "").Replace('\u200B'.ToString(), "").Replace("\r\n", "\n").Replace('\r', '\n').Replace(' ', ' ').Replace('’', '\'').Replace('‘', '\'')
            .Split('\n').Select(l => l.TrimEnd()).Where(l => l.Length > 0).ToList();
        int need = 0, fixedCount = 0, missed = 0;
        var damaged = new List<string>();
        var missedWords = new List<string>();
        if (got.Count != script.Lines.Count) damaged.Add($"{got.Count} lines instead of {script.Lines.Count}");
        for (int l = 0; l < script.Lines.Count; l++)
        {
            string[] n = script.Lines[l].Noisy.Split(' '), c = script.Lines[l].Clean.Split(' ');
            string[] g = l < got.Count ? got[l].Split(' ') : [];
            need += n.Zip(c).Count(p => p.First != p.Second);
            if (g.Length != c.Length) { damaged.Add($"line {l + 1}: {g.Length} words instead of {c.Length}: \"{(l < got.Count ? got[l] : "")}\""); continue; }
            for (int i = 0; i < c.Length; i++)
            {
                if (g[i] == c[i]) { if (n[i] != c[i]) fixedCount++; }
                else if (g[i] == n[i]) { missed++; missedWords.Add($"line {l + 1} word {i + 1}: \"{n[i]}\" (meant \"{c[i]}\")"); }
                else damaged.Add($"line {l + 1} word {i + 1}: \"{g[i]}\" (typed \"{n[i]}\", meant \"{c[i]}\")");
            }
        }
        var result = new Result(need, fixedCount, missed, damaged);
        result.MissedWords.AddRange(missedWords);
        return result;
    }

    /// <summary>Waits for the fixes to finish: the text unchanged for 3 s, at most 30 s.</summary>
    private static string Settle(Func<string> read)
    {
        string last = read();
        var still = Stopwatch.StartNew();
        var total = Stopwatch.StartNew();
        while (still.Elapsed < TimeSpan.FromSeconds(3) && total.Elapsed < TimeSpan.FromSeconds(30))
        {
            Thread.Sleep(250);
            string now = read();
            if (now != last) { last = now; still.Restart(); }
        }
        return last;
    }

    private static string VerifyFailures(AppUnderTest app)
    {
        string log = Path.Combine(app.DataDir, "diagnostics.log");
        if (!File.Exists(log)) return "0";
        var lines = File.ReadLines(log).Where(l => l.Contains(" verify failed:", StringComparison.Ordinal)).ToList();
        int repaired = File.ReadLines(log).Count(l => l.Contains("caret-repaired", StringComparison.Ordinal));
        return repaired > 0 ? $"{lines.Count} ({repaired} caret repaired)" : lines.Count.ToString();
    }

    private static void Report(string editor, Result s, long desyncs, string verifyFails, double idleCpu = 0, double typingCpu = 0, long peakMb = 0, int focusTaken = 0, string windows = "")
    {
        string dir = Path.Combine(Desk.Repo, "artifacts", "realtyping");
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, "summary.md");
        if (!File.Exists(path))
            File.WriteAllText(path, "| editor | fixed | missed | damaged | desyncs | verify failures | idle CPU | typing CPU | peak MB | focus taken | windows |\n|---|---|---|---|---|---|---|---|---|---|---|\n");
        File.AppendAllText(path, $"| {editor} | {s.Fixed}/{s.NeedFix} | {s.Missed} | {s.Damaged.Count} | {desyncs} | {verifyFails} | {idleCpu:P1} | {typingCpu:P1} | {peakMb} | {focusTaken} | {windows} |\n");
        if (s.Damaged.Count > 0) File.AppendAllText(Path.Combine(dir, $"{editor}-damage.txt"), string.Join("\n", s.Damaged) + "\n");
    }

    // ---- typing like a person --------------------------------------------------------------------------------------

    [DllImport("user32.dll")] private static extern nint GetKeyboardLayout(uint thread);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern short VkKeyScanExW(char ch, nint hkl);

    /// <summary>
    /// Real key presses, as the user's keyboard sends them: Shift goes down before a capital or symbol and comes up after
    /// it (D100's race), keys 45–140 ms apart, a short think now and then at a word end, Enter between messages, and no
    /// long pause until the end. The same seed gives the same rhythm every run.
    /// </summary>
    /// <summary>
    /// D126 (GA_RT_CHAOS=1, the nightly run): habits from real use that leave the text as it was, so each word is still
    /// scored in place: a wrong letter taken back with Backspace, a line break typed by mistake right after a capital
    /// (Shift still down when Enter went, WhatsApp, D124) and deleted again, a pause of 1.6–3 s mid-message (long fixes
    /// then go in while the user starts again), and bursts of fast keys.
    /// </summary>
    private static readonly bool Chaos = Environment.GetEnvironmentVariable("GA_RT_CHAOS") == "1";

    private static void Tap(ushort vk, Random rnd)
    {
        Press(vk, up: false);
        Thread.Sleep(rnd.Next(15, 45));
        Press(vk, up: true);
        Thread.Sleep(rnd.Next(45, 140));
    }

    private static void TypeLikeAPerson(Script script, int seed, bool shiftBreaks = false)
    {
        var rnd = new Random(seed);
        var habits = new Random(seed * 7919);   // its own stream, so seed 1 without chaos types exactly as before
        nint hkl = GetKeyboardLayout(0);
        int burst = 0;
        for (int l = 0; l < script.Lines.Count; l++)
        {
            foreach (char ch in script.Lines[l].Noisy)
            {
                if (Chaos && char.IsLower(ch) && habits.Next(25) == 0)
                {
                    char wrong = ch == 'z' ? 'x' : (char)(ch + 1);   // the key beside it, more or less
                    Tap((ushort)(VkKeyScanExW(wrong, hkl) & 0xFF), rnd);
                    Tap(0x08, rnd);   // Backspace
                }
                if (Chaos && burst == 0 && habits.Next(60) == 0) burst = habits.Next(6, 16);
                short scan = VkKeyScanExW(ch, hkl);
                int mods = scan >> 8;
                if (scan == -1 || (mods & ~1) != 0) new SendInputWriter(0).Type(ch.ToString());   // not on the keyboard: as text
                else
                {
                    ushort vk = (ushort)(scan & 0xFF);
                    bool shift = (mods & 1) != 0;
                    if (shift) { Press(0x10, up: false); Thread.Sleep(rnd.Next(20, 70)); }
                    Press(vk, up: false);
                    Thread.Sleep(rnd.Next(15, 45));
                    Press(vk, up: true);
                    if (shift && Chaos && char.IsUpper(ch) && habits.Next(6) == 0)
                    {
                        Tap(0x0D, rnd);   // Enter with Shift still down: a line break, not a send
                        Press(0x10, up: true);
                        Tap(0x08, rnd);   // seen and taken back
                    }
                    else if (shift) { Thread.Sleep(rnd.Next(5, 50)); Press(0x10, up: true); }
                }
                if (burst > 0) { burst--; Thread.Sleep(rnd.Next(15, 40)); }
                else Thread.Sleep(rnd.Next(45, 140));
                if (ch == ' ' && rnd.Next(10) == 0) Thread.Sleep(rnd.Next(300, 900));   // a short think, never 1.5 s (4.6.b)
                if (Chaos && ch == ' ' && habits.Next(14) == 0) Thread.Sleep(habits.Next(1600, 3000));   // a real pause mid-message
            }
            int inner = l < script.InnerBreaks.Count ? script.InnerBreaks[l] : 0;
            if (inner > 0 && l < script.Lines.Count - 1)
            {
                // D195: a break inside a message: Shift+Enter in a chat box (where Enter sends), Enter everywhere else
                // (Shift+Enter there is a soft line break, which a rich text box keeps on the same paragraph).
                for (int b = 0; b < inner; b++)
                {
                    if (shiftBreaks) { Press(0x10, up: false); Thread.Sleep(rnd.Next(20, 60)); }
                    Tap(0x0D, rnd);
                    if (shiftBreaks) Press(0x10, up: true);
                    Thread.Sleep(rnd.Next(80, 250));
                }
            }
            else if (l < script.Lines.Count - 1)
            {
                // D195: people stop when a message is done, to read it over before sending it or starting the next; a fix
                // on an earlier line waits for such a pause (D117). Without it, every sign-off fix expired.
                if (ShapesSet) Thread.Sleep(rnd.Next(2000, 3500));
                Press(0x0D, up: false);
                Thread.Sleep(rnd.Next(15, 45));
                Press(0x0D, up: true);
                Thread.Sleep(rnd.Next(150, 400));
            }
        }
    }

    private static void Press(ushort vk, bool up) => Desk.Key1(vk, up);
}
