using System.Text;
using System.Text.RegularExpressions;
using GlobalAutocorrect.Core.Instant;
using GlobalAutocorrect.Core.Tests.Instant;
using GlobalAutocorrect.Core.Tests.Simulated;
using Xunit;

namespace GlobalAutocorrect.Core.Tests.Engine;

/// <summary>
/// D203 (user, 2026-12-02: "how many different types of typing can there be... bullet points, tabulations, enumerated
/// lists... are we really vigorously testing against all these?"): the random-typing fuzzer (D61) checks only that each
/// write deletes what it meant to, so a write that meant the wrong thing (a sign-off comma dropped, a bullet deleted)
/// passed. This one knows the right answer. Each session is planned first: lines of every kind (prose, greetings and
/// sign-offs, bulleted, numbered, lettered and nested lists with Tab, links, emails, prices, times, quotes, brackets,
/// capitals, emoji, code words, hashtags), typos in plain words only, and later actions (clicking back to insert words
/// mid-paragraph, selecting a word and typing over it, Ctrl+Backspace and retyping, pasting, slips taken back with
/// Backspace, pauses and bursts). A model of the document keeps each token as typed and as meant. At the end every token
/// must show as typed (a miss) or as meant (a fix), a capital at a line or sentence start allowed; anything else (a mark,
/// a bullet, a line break or a word lost, moved or changed) is damage, and fails. GA_STRESS_SESSIONS for a long run.
/// </summary>
public sealed class StressFuzzTests
{
    // ---- content ----------------------------------------------------------------------------------------------------

    private static readonly string[] Prose =
    [
        "please let me know if the meeting tomorrow morning still works for everyone",
        "we have finished the report and will send it over before the end of the day",
        "could you check the budget figures again because something looks wrong",
        "thanks for your help with the customer issue last week",
        "the train was delayed so I will be about twenty minutes late",
        "I think we should move the deadline to next Friday",
        "can you send me the latest version of the presentation",
        "the new settings are working properly on my computer now",
        "remember to bring your laptop and the charger to the workshop",
        "we need to order more paper for the printer in the office",
        "it would be great to catch up over coffee sometime next week",
        "the delivery should arrive between nine and twelve on Monday",
    ];

    private static readonly string[] Items =
    [
        "check the budget figures", "book the meeting room", "send the slides to everyone", "update the project plan",
        "confirm the delivery date", "reply to the customer email", "review the draft contract", "plan the team lunch",
        "chase the outstanding invoices", "test the new software", "print the agenda", "water the plants",
    ];

    private static readonly string[] Names = ["Sarah", "James", "Priya", "Tom", "Aisha", "Daniel", "Chloe", "Ben"];
    private static readonly string[] Greetings = ["Hi {n},", "Hello {n},", "Dear {n},", "Morning {n},", "Hi all,", "Hi team,"];
    private static readonly string[] SignOffs = ["Kind regards,", "Best wishes,", "Many thanks,", "Thanks,", "Cheers,", "Speak soon,"];

    /// <summary>Tokens never typed wrong: the app must leave every one exactly as it is.</summary>
    private static readonly string[] Specials =
    [
        "https://example.com/report", "www.example.org", "sam@example.co.uk", "£12.50", "$300", "10:30", "9.30am",
        "3rd June", "2,500", "ASAP", "URGENT", "🙂", "👍", "\"great\"", "(see below)", "[draft]", "user_id", "#teamwork",
        "v2.4", "Q3", "50%", "e.g.", "etc.", "TODO:", "N/A", "&",
        // D213: markdown, units, dates and times
        "**important**", "`npm install`", "*really*", "5kg", "12°C", "2026-03-14", "14:00", "1h 30m", "16GB", "2.5 litres", "£1,250.00",
    ];

    // D213: the torture set's kinds of line (DataGen Torture.cs): whole lines that must stay exactly as typed.
    private static readonly string[] CapsLines = ["PLEASE READ BEFORE THE MEETING", "OFFICE CLOSED ON FRIDAY", "URGENT: SERVER DOWN", "FINAL REMINDER"];
    private static readonly string[] TitleLines = ["Quarterly Budget Review", "Notes From The Planning Session", "Project Update And Next Steps", "Delivery Schedule For March"];
    private static readonly string[] MarkdownLines = ["# Weekly update", "## Next steps", "> Can you send the figures by Friday?", "> Sorry for the delay on this one."];
    private static readonly string[] TableRows = ["Item\tQty\tPrice", "Paper\t12\t£4.50", "Name\tRole\tStart date", "Mon\t4B\t09:30", "North\t1,200\t+21%"];
    private static readonly string[] OneWords = ["ok", "Thanks", "Sure", "Done", "Noted", "Agreed", "Perfect", "Brilliant", "Tomorrow", "Absolutely"];

    private static readonly string[] ListPrefixes = ["- ", "* ", "• ", "1. ", "2. ", "3. ", "a) ", "b) ", "(i) ", "\t- ", "\t\t- ", "    - ", "1) "];

    // ---- the document model -----------------------------------------------------------------------------------------

    private sealed class Tok(string clean, bool word, bool special = false)
    {
        public string Clean = clean;
        public string Noisy = clean;
        public readonly bool Word = word, Special = special;
        public bool SentenceStart;   // a capital is allowed here
        public string Kind = "";     // line kind, for the per-kind score
        public IEnumerable<string> Forms()
        {
            yield return Clean;
            if (Noisy != Clean) yield return Noisy;
            if (Word && SentenceStart)
            {
                yield return Cap(Clean);
                yield return Cap(Noisy);
            }
        }
    }

    private static string Cap(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    /// <summary>
    /// Words, spaces and the marks between them, each its own token; specials stay whole. D213: a word is letters of any
    /// alphabet ("réunion" is one word, not "r", "é", "union"). <paramref name="keep"/>: the whole line stays as typed.
    /// </summary>
    private static List<Tok> Tokens(string text, string kind, bool keep = false)
    {
        var list = new List<Tok>();
        foreach (Match m in Regex.Matches(text, @"(?<sp>\s+)|(?<w>\p{L}+(?:'\p{L}+)?)|(?<o>\S)"))
        {
            var t = m.Groups["sp"].Success ? new Tok(m.Value, false, keep) : m.Groups["w"].Success ? new Tok(m.Value, true, keep) : new Tok(m.Value, false, keep);
            t.Kind = kind;
            list.Add(t);
        }
        return list;
    }

    /// <summary>GA_STRESS_PAUSE=1: a pause after every line (an experiment: are misses about timing or refusals?).</summary>
    private static readonly bool AlwaysPause = Environment.GetEnvironmentVariable("GA_STRESS_PAUSE") == "1";

    /// <summary>GA_STRESS_NOMID=1: no clicks back, overtyping, Ctrl+Backspace or paste (an experiment).</summary>
    private static readonly bool NoMid = Environment.GetEnvironmentVariable("GA_STRESS_NOMID") == "1";

    private sealed class Session
    {
        private readonly Random _r;
        private readonly List<Tok> _doc = [];
        private readonly Dictionary<string, string> _typos = new(StringComparer.Ordinal);
        private readonly HashSet<string> _cleanWords = new(StringComparer.OrdinalIgnoreCase);
        private readonly Harness _h;
        private readonly StringBuilder _ops = new();
        public readonly List<string> Problems = [];
        public readonly Dictionary<string, (int Need, int Fixed)> ByKind = [];
        /// <summary>Why fixes didn't land: the engine's reason for each write it dropped (its first word).</summary>
        public readonly Dictionary<string, int> Dropped = [];
        public bool Browser;

        public Session(int seed)
        {
            _r = new Random(seed);
            _h = new Harness(model: Model, latencyMs: 150 + _r.Next(450));
            // Half the sessions like a browser (fixes placed through UI Automation, D122), half like a desktop editor (arrows).
            Browser = _r.Next(2) == 0;
            _h.Ed.CanPlaceCaret = Browser;
            if (Environment.GetEnvironmentVariable("GA_STRESS_TRACE") == "1")
            {
                _h.Engine.Corrected += n => Console.Error.WriteLine($"TRACE write {n.Layer} dist={n.CaretDistance} '{n.Original}'->'{n.Replacement}' field-tail='{Show(_h.Ed.Text[Math.Max(0, _h.Ed.Text.Length - 30)..])}' typed-tail='{Show(_h.Engine.Session.Typed[Math.Max(0, _h.Engine.Session.Length - 30)..])}'");
                _h.Engine.WriteDropped += (layer, reason) => Console.Error.WriteLine($"TRACE dropped {layer} {reason}");
            }
            _h.Engine.WriteDropped += (layer, reason) => { string k = $"{layer}:{reason.Split(' ')[0]}"; Dropped[k] = Dropped.GetValueOrDefault(k) + 1; };
        }

        // The stand-in model knows every typo's right answer and changes nothing else.
        private string Model(string context) => Regex.Replace(context, @"\p{L}+(?:'\p{L}+)?",
            m => _typos.TryGetValue(m.Value, out var good) ? InstantCorrector.MatchCase(m.Value, good) : m.Value);

        // ---- planning ----------------------------------------------------------------------------------------------

        private List<Tok> Line()
        {
            int k = _r.Next(100);
            string kind, text;
            bool keep = false;
            if (k < 22) { kind = "prose"; text = ProseLine(); }
            else if (k < 29) { kind = "greeting"; text = Pick(Greetings).Replace("{n}", Pick(Names)); }
            else if (k < 36) { kind = "signoff"; text = Pick(SignOffs); }
            else if (k < 58) { kind = "list"; text = Pick(ListPrefixes) + (_r.Next(3) == 0 ? ProseLine() : Pick(Items)); }
            else if (k < 64) { kind = "short"; text = Pick(["Thanks!", "Will do.", "Sounds good.", "No problem.", "See you then.", "Great news!"]); }
            else if (k < 68) { kind = "name"; text = Pick(Names); }
            // D213: the torture set's kinds of line.
            else if (k < 72) { kind = "foreign"; text = Pick(GlobalAutocorrect.DataGen.Shapes.ForeignSentences); keep = true; }
            else if (k < 75)
            {
                // English and another language on one line: only the English words have typos.
                kind = "foreign-mixed";
                var en = Tokens(ProseLine().TrimEnd(',') + ". ", kind);
                var other = Tokens(Pick(GlobalAutocorrect.DataGen.Shapes.ForeignSentences), kind, keep: true);
                return Starts([.. en, .. other]);
            }
            else if (k < 79) { kind = "accent"; var (s, _) = Pick(GlobalAutocorrect.DataGen.Shapes.AccentSentences); text = s; }
            else if (k < 82) { kind = "caps"; text = Pick(CapsLines); keep = true; }
            else if (k < 85) { kind = "title"; text = Pick(TitleLines); }
            else if (k < 88) { kind = "lower"; text = Pick(Prose); }   // all lower case, no specials
            else if (k < 91) { kind = "markdown"; text = Pick(MarkdownLines); keep = true; }
            else if (k < 93) { kind = "table"; text = Pick(TableRows); keep = true; }
            else if (k < 96) { kind = "long"; text = string.Join(' ', Enumerable.Range(0, 4 + _r.Next(3)).Select(_ => ProseLine().TrimEnd(',') + ".")); }
            else { kind = "oneword"; text = Pick(OneWords); }
            return Starts(Tokens(text, kind, keep));
        }

        /// <summary>The first word of the line, and after a sentence end, may be given a capital by the app.</summary>
        private static List<Tok> Starts(List<Tok> toks)
        {
            bool start = true;
            foreach (var t in toks)
            {
                if (t.Word) { t.SentenceStart = start; start = false; }
                else if (t.Clean is "." or "!" or "?") start = true;
            }
            return toks;
        }

        private string ProseLine()
        {
            var words = Pick(Prose).Split(' ').ToList();
            if (_r.Next(2) == 0) words[0] = Cap(words[0]);
            int specials = _r.Next(3);
            for (int i = 0; i < specials; i++) words.Insert(1 + _r.Next(words.Count - 1), Pick(Specials));
            return string.Join(' ', words) + Pick(["", ".", ".", "?", "!", ","]);
        }

        private T Pick<T>(IReadOnlyList<T> list) => list[_r.Next(list.Count)];

        /// <summary>Marks specials (never typed wrong) and gives some plain words a typo the dictionary doesn't know.</summary>
        private void AddTypos(List<Tok> toks)
        {
            foreach (var t in toks)
            {
                if (t.Special || (t.Word && Specials.Any(s => s.Contains(t.Clean, StringComparison.Ordinal) && s != t.Clean))) continue;
                if (t.Word && t.Clean.Any(c => char.IsLetter(c) && !char.IsAsciiLetter(c))) continue;   // D213: "café", "naïve" stay as typed
                if (!t.Word || t.Clean.Length < 3 || Names.Contains(t.Clean) || _r.NextDouble() > 0.18) continue;
                for (int tries = 0; tries < 6; tries++)
                {
                    string typo = Typo(t.Clean);
                    if (typo == t.Clean || _cleanWords.Contains(typo) || HunspellTests.Shared.IsValid(typo)) continue;
                    // D213: nor a contraction without its apostrophe ("his" slipped to "hes" is "he's" to anyone).
                    if (Enumerable.Range(1, typo.Length - 1).Any(i => HunspellTests.Shared.IsValid(typo[..i] + "'" + typo[i..]))) continue;
                    if (_typos.TryGetValue(typo, out var other) && other != t.Clean) continue;
                    _typos[typo] = t.Clean;
                    t.Noisy = typo;
                    break;
                }
            }
        }

        private string Typo(string w)
        {
            int i = 1 + _r.Next(w.Length - 2);
            return _r.Next(5) switch
            {
                0 => w[..i] + w[i + 1] + w[i] + w[(i + 2)..],
                1 => w.Remove(i, 1),
                2 => w.Insert(i, w[i].ToString()),
                3 => w.Insert(i, "qwertyuiopasdfghjklzxcvbnm"[_r.Next(26)].ToString()),
                _ => w[..i] + "qwertyuiopasdfghjklzxcvbnm"[_r.Next(26)] + w[(i + 1)..],
            };
        }

        // ---- playing -----------------------------------------------------------------------------------------------

        public void Play()
        {
            try
            {
                int lines = 1 + _r.Next(8);   // D213: one line to eight
                var plan = new List<List<Tok>>();
                for (int i = 0; i < lines; i++) plan.Add(Line());
                foreach (var l in plan) foreach (var t in l) if (t.Word) _cleanWords.Add(t.Clean);
                foreach (var l in plan) AddTypos(l);

                for (int i = 0; i < plan.Count; i++)
                {
                    if (i > 0) TypeToks([new Tok(_r.Next(4) == 0 ? (_r.Next(5) == 0 ? "\n\n\n" : "\n\n") : "\n", false)]);   // D213: two blank lines too
                    TypeToks(plan[i]);
                    if (_r.Next(3) == 0 || AlwaysPause) Wait(1600 + _r.Next(2000));   // a real pause: the AI, look-back and line-above fixes
                    if (i >= 1 && _r.Next(4) == 0 && !NoMid) MidAction();
                }
                Wait(9000);
                Check(final: true);
                if (_h.Counters.Desyncs > 0) Problems.Add($"{_h.Counters.Desyncs} desync(s)");
            }
            catch (Exception e) { Problems.Add($"threw {e.GetType().Name}: {e.Message} at {e.StackTrace?.Split('\n')[0].Trim()}"); }
        }

        /// <summary>Types tokens at the caret (as typed, with slips taken back now and then) and adds them to the model there.</summary>
        private void TypeToks(List<Tok> toks, int? at = null)
        {
            int index = at ?? _doc.Count;
            _doc.InsertRange(index, toks);
            foreach (var t in toks)
            {
                _ops.Append(t.Noisy.Replace("\n", "⏎").Replace("\t", "⇥"));
                foreach (char c in t.Noisy)
                {
                    if (char.IsLower(c) && _r.Next(40) == 0) { Key((char)(c == 'z' ? 'x' : c + 1)); Send(_h.Ed.Backspace()); _ops.Append("⌫"); }
                    Key(c);
                }
            }
        }

        private void Key(char c)
        {
            int gap = _r.Next(10) < 8 ? 30 + _r.Next(110) : 180 + _r.Next(500);
            for (; gap > 25; gap -= 25) { _h.Clock.Advance(25); _h.Engine.Tick(); }
            _h.Clock.Advance(gap);
            Send(_h.Ed.TypeChar(c));
        }

        /// <summary>D206: the engine's own time per key (microseconds), the field's reading aside.</summary>
        public readonly List<double> KeyMicros = [];

        private void Send(Core.Session.KeyInput k)
        {
            long t = System.Diagnostics.Stopwatch.GetTimestamp();
            _h.Engine.OnInput(k);
            _h.Engine.Tick();
            KeyMicros.Add(System.Diagnostics.Stopwatch.GetElapsedTime(t).TotalMicroseconds);
        }

        private void Wait(int ms) => _h.Wait(ms);

        /// <summary>
        /// Something people do besides typing on: click back into a line to add words, select a word and type another over
        /// it, take the last word back with Ctrl+Backspace and type it again, or paste. Then back to the end (Ctrl+End).
        /// </summary>
        private void MidAction()
        {
            var pos = Check(final: false);
            if (pos is null) return;   // already damaged: reported
            int a = _r.Next(4);
            if (a == 0)
            {
                // Insert " word word" after a word somewhere earlier.
                var spots = Enumerable.Range(0, _doc.Count).Where(i => _doc[i].Word && i + 1 < _doc.Count && _doc[i + 1].Clean == " ").ToList();
                if (spots.Count == 0) return;
                int i = Pick(spots);
                _ops.Append($"<click after {_doc[i].Clean}>");
                _h.Ed.Caret = pos[i + 1];
                Send(_h.Ed.MoveCaret(0));
                var add = Tokens(" " + string.Join(' ', Pick(Items).Split(' ').Take(1 + _r.Next(3))), _doc[i].Kind);
                foreach (var t in add) if (t.Word) _cleanWords.Add(t.Clean);
                AddTypos(add);
                TypeToks(add, i + 1);
            }
            else if (a == 1)
            {
                // Select a correct word (Shift+Left over it) and type a different one over it.
                var spots = Enumerable.Range(0, _doc.Count).Where(i => _doc[i].Word && !_doc[i].Special && _doc[i].Noisy == _doc[i].Clean && _doc[i].Clean.Length >= 3).ToList();
                if (spots.Count == 0) return;
                int i = Pick(spots);
                string replacement = Pick(["today", "soon", "later", "again", "really", "quickly", "properly"]);
                _ops.Append($"<overtype {_doc[i].Clean}→{replacement}>");
                _h.Ed.Caret = pos[i + 1];
                Send(_h.Ed.MoveCaret(0));
                var (sel, del) = _h.Ed.SelectBackAndDelete(pos[i + 1] - pos[i]);
                Send(sel); Send(del);
                var t = new Tok(replacement, true) { Kind = _doc[i].Kind };
                _doc.RemoveAt(i);
                TypeToks([t], i);
            }
            else if (a == 2 && _doc.Count > 0 && _doc[^1].Word)
            {
                // Ctrl+Backspace over the last word, then type it again (correctly this time).
                _ops.Append("<ctrl-bksp>");
                var last = _doc[^1];
                _h.Ed.Caret = _h.Ed.Text.Length;
                Send(_h.Ed.MoveCaret(0));
                Send(_h.Ed.DeleteWordBack());
                _doc.RemoveAt(_doc.Count - 1);
                TypeToks([new Tok(last.Clean, true) { Kind = last.Kind, SentenceStart = last.SentenceStart }]);
            }
            else
            {
                // Paste a phrase at the end (no typos: pasted text is someone else's, the app may leave it or fix it).
                var add = Tokens(" " + Pick(Items), "paste");
                _ops.Append("<paste>");
                _h.Ed.Caret = _h.Ed.Text.Length;
                Send(_h.Ed.MoveCaret(0));
                _doc.AddRange(add);
                Send(_h.Ed.Paste(string.Concat(add.Select(t => t.Clean))));
                return;
            }
            // Back to the end, as people do (Ctrl+End).
            _h.Ed.Caret = _h.Ed.Text.Length;
            Send(_h.Ed.MoveCaret(0));
        }

        /// <summary>
        /// Lines the field's text up against the model, token by token. Returns each token's start in the field (and the
        /// end), or null after reporting damage: a token showing as neither typed, meant, nor capitalised where allowed.
        /// </summary>
        private int[]? Check(bool final)
        {
            string text = _h.Ed.Text;
            var starts = new int[_doc.Count + 1];
            int p = 0;
            for (int i = 0; i < _doc.Count; i++)
            {
                starts[i] = p;
                var t = _doc[i];
                string? hit = t.Forms().Distinct().OrderByDescending(f => f.Length)
                    .FirstOrDefault(f => p + f.Length <= text.Length && string.CompareOrdinal(text, p, f, 0, f.Length) == 0
                        && (!t.Word || p + f.Length == text.Length || !char.IsLetter(text[p + f.Length])));
                if (hit is null)
                {
                    string want = string.Join(" | ", t.Forms().Distinct().Select(f => $"\"{Show(f)}\""));
                    string got = Show(text.Substring(p, Math.Min(24, text.Length - p)));
                    Problems.Add($"damage at token {i} ({t.Kind}): expected {want}, field has \"{got}\" (before: \"{Show(text[Math.Max(0, p - 30)..p])}\")");
                    return null;
                }
                if (final && t.Word && t.Noisy != t.Clean)
                {
                    var (need, fixd) = ByKind.GetValueOrDefault(t.Kind);
                    ByKind[t.Kind] = (need + 1, fixd + (string.Equals(hit, t.Clean, StringComparison.OrdinalIgnoreCase) ? 1 : 0));
                }
                p += hit.Length;
            }
            starts[_doc.Count] = p;
            if (p != text.Length) { Problems.Add($"damage at the end: the field has \"{Show(text[p..])}\" more than typed"); return null; }
            return starts;
        }

        private static string Show(string s) => s.Replace("\n", "⏎").Replace("\t", "⇥");

        public string Ops => _ops.ToString();
        public GlobalAutocorrect.Core.Telemetry.Counters Counters => _h.Counters;
        public string Text => Show(_h.Ed.Text);
    }

    [Fact]
    public void R4_D203_BrutalTypingNeverDamagesTheText()
    {
        int sessions = int.TryParse(Environment.GetEnvironmentVariable("GA_STRESS_SESSIONS"), out var v) ? v : 120;
        // Failures grouped by kind (what was expected where), one example each: one common kind mustn't hide the rest.
        var kinds = new Dictionary<string, (int Count, string Example)>();
        int failed = 0;
        var totals = new Dictionary<string, (int Need, int Fixed)>();
        var dropped = new Dictionary<string, int>();
        var counts = new Dictionary<string, long>();
        var micros = new List<double>();
        int from = int.TryParse(Environment.GetEnvironmentVariable("GA_STRESS_FROM"), out var fromSeed) ? fromSeed : 1;   // replay one seed
        for (int seed = from; seed < from + sessions; seed++)
        {
            var s = new Session(seed);
            s.Play();
            foreach (var (k0, (n, f)) in s.ByKind) { string k = (s.Browser ? "browser " : "desktop ") + k0; var (a, b) = totals.GetValueOrDefault(k); totals[k] = (a + n, b + f); }
            foreach (var (k, n) in s.Dropped) dropped[k] = dropped.GetValueOrDefault(k) + n;
            foreach (var (k, n) in s.Counters.Snapshot()) counts[k] = counts.GetValueOrDefault(k) + n;
            micros.AddRange(s.KeyMicros);
            if (s.Problems.Count == 0) continue;
            failed++;
            string p = s.Problems[0];
            string key = Regex.Replace(Regex.Match(p, @"^[^:]*?(expected [^,]*|desync|threw [A-Za-z]+|damage at the end)").Value, @"token \d+ ", "");
            var (c, ex) = kinds.GetValueOrDefault(key);
            kinds[key] = (c + 1, ex ?? $"seed {seed}: {p}\n    ops: {s.Ops}\n    field: {s.Text}");
        }
        string score = string.Join(", ", totals.OrderBy(k => k.Key).Select(k => $"{k.Key} {k.Value.Fixed}/{k.Value.Need}"));
        string why = string.Join(", ", dropped.OrderByDescending(k => k.Value).Select(k => $"{k.Key} {k.Value}"));
        micros.Sort();
        double P(double q) => micros.Count == 0 ? 0 : micros[(int)Math.Min(micros.Count - 1, q * micros.Count)];
        string perKey = $"engine per key: p50 {P(0.5):0} us, p99 {P(0.99):0} us, max {P(1):0} us over {micros.Count} keys";
        TestContext.Current.SendDiagnosticMessage($"stress: {sessions} sessions, fixed by kind: {score}; dropped: {why}");
        // Also in a file: the score is the point of a long run (GA_STRESS_SESSIONS), pass or fail.
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "ga-stress-score.txt"), string.Join(Environment.NewLine, $"{sessions} sessions, {failed} damaged", $"fixed by kind: {score}", $"dropped: {why}", perKey, "counters: " + string.Join(", ", counts.Select(k => $"{k.Key} {k.Value}"))));
        // D206: the engine's own work per key stays far below anything a typist could notice (measured: p99 about 50 us).
        Assert.True(P(0.99) < 2000, $"the engine took {P(0.99):0} us per key at the 99th percentile (budget 2,000 us): {perKey}");
        Assert.True(failed == 0, $"{failed} of {sessions} sessions damaged the text (fixed by kind: {score}), {kinds.Count} kinds:\n" +
            string.Join("\n", kinds.OrderByDescending(k => k.Value.Count).Take(10).Select(k => $"[{k.Value.Count}x] {k.Value.Example}")));
    }

    /// <summary>
    /// D229 (nightly fuzz, seed 10866: "laee!" became "laet!"): an answer came back after our fix for "willl" had shortened
    /// the text it was asked about, and its one-letter fix went in one letter late. Seeds that once damaged the text.
    /// </summary>
    [Theory]
    [InlineData(10866)]
    public void R4_D229_AFixWrittenInsideAnAskedTextMovesNoOtherFix(int seed)
    {
        var s = new Session(seed);
        s.Play();
        Assert.True(s.Problems.Count == 0, $"seed {seed}: {string.Join("; ", s.Problems)}\n    ops: {s.Ops}\n    field: {s.Text}");
    }
}
