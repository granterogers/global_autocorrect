using System.Text.RegularExpressions;

namespace GlobalAutocorrect.DataGen;

/// <summary>
/// D213 (user, 2026-12-02: "more than just single lines, double lines, triple lines, quadruple lines, different paragraphs,
/// numeration, bullet points, uppercase, lowercase, different languages, etc."): the "torture" set. Each message is built
/// from blocks of the ways people enter text: 1 to 4 lines, paragraphs with blank lines, numbered, lettered and nested
/// lists, Tab indents, lines in ALL CAPS, all lower case and Title Case, whole sentences in French, Spanish, German and
/// Italian (the app leaves another language alone, D116), accented words, markdown (headings, bold, code, quoted replies),
/// tab-separated table rows, paragraphs longer than the 390 characters the app reads back, one-word replies, and numbers
/// with units, dates and times. Slips go only into plain English words; everything that must stay as typed is in "keep".
/// </summary>
public static partial class Shapes
{
    private enum SlipMode { None, Line, Words, Title }

    /// <summary>One line: a prefix that stays as typed (list marker, indent), its text, how slips go in, what must stay.</summary>
    private sealed record TLine(string Text, SlipMode Mode, IReadOnlyList<string> Keep, string Prefix = "")
    {
        /// <summary>Typed all in lower case; the clean line has its first letter capitalised (the app's right answer).</summary>
        public bool LowerFirst { get; init; }
        /// <summary>How many slips a whole-line mix makes (0: one per 12 words, and only on three lines in four).</summary>
        public int Slips { get; init; }
        /// <summary>Every plain word slipped (a one-word reply).</summary>
        public bool AllWords { get; init; }
    }

    private static readonly (string Level, int Weight)[] TortureLevels =
    [
        ("Lines", 11), ("Paragraphs", 9), ("Lists", 13), ("Case", 9), ("Foreign", 10), ("Accents", 6), ("Markdown", 8),
        ("Table", 5), ("Long", 7), ("OneWord", 6), ("Units", 8), ("Mixed", 8),
    ];

    /// <summary>Everyday sentences in four languages. Each must read as foreign to LanguageGuess (checked by the tests).</summary>
    public static readonly string[] ForeignSentences =
    [
        // French
        "Je suis désolé, je ne peux pas venir demain.", "Merci beaucoup pour votre aide.",
        "Nous avons une réunion avec le client cet après-midi.", "Est-ce que vous pouvez m'envoyer le document?",
        "Bonjour à tous, le déjeuner est prêt.", "Il fait très beau aujourd'hui.",
        // Spanish
        "Hola, ¿cómo estás?", "Muchas gracias por tu ayuda.", "Nos vemos mañana en la oficina.",
        "Lo siento, no puedo ir a la reunión.", "¿Puedes enviarme el informe por correo?", "Buenos días a todos, el café está listo.",
        // German
        "Vielen Dank für deine Hilfe.", "Ich bin heute im Büro.", "Guten Morgen, wie geht es dir?",
        "Wir sehen uns morgen um zehn Uhr.", "Das ist eine sehr gute Idee.", "Kannst du mir bitte die Datei schicken?",
        // Italian
        "Grazie mille per il tuo aiuto.", "Ci vediamo domani in ufficio.", "Buongiorno a tutti, come state?",
        "Non posso venire alla riunione oggi.", "Questa è una buona idea.", "Mi puoi mandare il file, per favore?",
    ];

    private static readonly string[] ForeignIntros =
    [
        "Quick message from the Paris office:", "Forwarding this from our partners:", "My reply to the supplier was:",
        "Here is what the client wrote back:", "The note on the parcel said:", "Translation still to follow, but they said:",
    ];

    /// <summary>English sentences with a borrowed, accented word or name (kept as typed: never "cafe" for "café").</summary>
    public static readonly (string Sentence, string Keep)[] AccentSentences =
    [
        ("shall we meet at the café near the station", "café"), ("I have updated my résumé and attached it here", "résumé"),
        ("that was a bit naïve of me, sorry about that", "naïve"), ("the façade of the building is being repaired next week", "façade"),
        ("my fiancée is coming to the party on Saturday", "fiancée"), ("I had a strong sense of déjà vu in that meeting", "déjà vu"),
        ("the crème brûlée at the restaurant was amazing", "crème brûlée"), ("can you add jalapeño to the pizza order", "jalapeño"),
        ("we bought a piñata for the birthday party", "piñata"), ("a glass of rosé would be lovely after work", "rosé"),
        ("it sounds like a cliché but practice really helps", "cliché"), ("Zoë and Renée will join the call later", "Zoë and Renée"),
        ("José sent the figures over this morning", "José"), ("the soirée starts at eight on Friday evening", "soirée"),
        ("she has been his protégé for about three years", "protégé"), ("the entrée was small but the dessert was excellent", "entrée"),
    ];

    private static readonly string[] Headings = ["# Weekly update", "## Next steps", "### Notes", "# Meeting summary", "## Actions", "## Open questions"];

    private static readonly (string Sentence, string Keep)[] MarkdownSentences =
    [
        ("please read the **important** part before the call", "**important**"), ("run `npm install` before you start the build", "`npm install`"),
        ("the setting you need is `autoSave: true` in the config", "`autoSave: true`"), ("use `git pull --rebase` first to avoid conflicts", "`git pull --rebase`"),
        ("the full details are in [the report](https://example.com/report) now", "[the report](https://example.com/report)"),
        ("this is **not** ready to send to the customer yet", "**not**"), ("the file is called `budget_2026_v3.xlsx` on the drive", "`budget_2026_v3.xlsx`"),
        ("we should *really* finish this before the holidays", "*really*"),
    ];

    private static readonly string[] QuotedReplies =
    [
        "> Can you send the figures by Friday?", "> Are we still on for lunch tomorrow?", "> I think the second option is better.",
        "> Please confirm the delivery address.", "> Sorry for the delay on this one.",
    ];

    private static readonly string[][][] Tables =
    [
        [["Item", "Qty", "Price"], ["Paper", "12", "£4.50"], ["Pens", "30", "£9.00"], ["Toner", "2", "£84.99"]],
        [["Name", "Role", "Start date"], ["Sarah", "Designer", "3rd June"], ["Tom", "Engineer", "14/07/2026"], ["Priya", "Manager", "1 Aug"]],
        [["Day", "Room", "Time"], ["Mon", "4B", "09:30"], ["Wed", "Main hall", "14:00"], ["Fri", "4B", "11.15am"]],
        [["Region", "Q3", "Q4", "Change"], ["North", "1,200", "1,450", "+21%"], ["South", "980", "910", "-7%"]],
    ];

    private static readonly string[] TableIntros = ["Here are the numbers from the stock check:", "The rota for next week is below:", "I pasted the table from the spreadsheet:", "These are the figures we discussed:"];

    private static readonly string[] OneWords =
    [
        "ok", "Yes", "No", "Thanks", "Sure", "Done", "Noted", "Agreed", "Perfect", "Great", "Brilliant", "Lovely", "Cheers",
        "Absolutely", "Definitely", "Tomorrow", "Maybe", "Congratulations", "Sorry", "Yep", "Nope", "Thanks!", "Done.", "Sure?",
        "Received", "Understood", "Excellent", "Fantastic", "Wonderful", "Hello",
    ];

    private static readonly string[] AllCapsLines =
    [
        "PLEASE READ BEFORE THE MEETING", "DO NOT REPLY TO THIS EMAIL", "OFFICE CLOSED ON FRIDAY", "URGENT: SERVER DOWN",
        "FINAL REMINDER", "SALE ENDS AT MIDNIGHT", "NO PARKING IN FRONT OF THE GATE", "HAPPY BIRTHDAY SARAH",
    ];

    private static readonly string[] TitleLines =
    [
        "Quarterly Budget Review", "Notes From The Planning Session", "Agenda For The Team Away Day", "Project Update And Next Steps",
        "Delivery Schedule For March", "Welcome To The Customer Portal", "Minutes Of The Board Meeting", "Health And Safety Training",
    ];

    // Numbers with units, dates and times: each kept as typed.
    private static readonly Dictionary<string, string[]> UnitPools = new()
    {
        ["w"] = ["5kg", "2.5 kg", "750g", "12lbs"], ["t"] = ["14:00", "09:45", "6pm", "11.30am", "10:15"], ["t2"] = ["16:30", "5pm", "12.45pm"],
        ["d"] = ["Tue 4 Mar", "2026-03-14", "14/07/2026", "3rd June", "Friday 12th"], ["d2"] = ["1 April 2027", "2026-04-02", "the 21st"],
        ["temp"] = ["12°C", "-3°C", "21 degrees", "75°F"], ["dist"] = ["120 miles", "45km", "3.2 km"], ["dur"] = ["1h 30m", "45 mins", "2.5 hours"],
        ["spec"] = ["16GB RAM", "a 512GB SSD", "an i7 CPU"], ["qty"] = ["2.5 litres", "500ml", "3 tins"], ["pct"] = ["12%", "3.5%", "10-15%"],
        ["q"] = ["Q3", "Q4 2026", "FY25/26"], ["money"] = ["£1,250.00", "$3.2m", "€450", "£1.2m"],
    };

    private static readonly string[] UnitTemplates =
    [
        "the box weighs {w} and needs to be collected by {t}", "the meeting is on {d} at {t} in room four",
        "it was {temp} this morning so bring a warm coat", "we drove {dist} to get there and it took {dur}",
        "the new laptop has {spec} and a much better screen", "please book the room from {t} until {t2}",
        "the deadline has moved from {d} to {d2}", "we will need {qty} of paint for the hallway",
        "sales were up {pct} in {q} compared with last year", "the invoice for {money} is due on {d}",
    ];

    private static readonly string[] Numbered = ["1. ", "2. ", "3. ", "4. ", "5. "];
    private static readonly string[] NumberedParen = ["1) ", "2) ", "3) ", "4) ", "5) "];
    private static readonly string[] Lettered = ["a. ", "b. ", "c. ", "d. ", "e. "];
    private static readonly string[] LetteredParen = ["a) ", "b) ", "c) ", "d) ", "e) "];

    /// <summary>D213: the torture set (see the class summary). Paragraphs come from the tuning set only (6.1).</summary>
    public static List<ShapeItem> GenerateTorture(IReadOnlyList<string> paragraphs, int seed, int count)
    {
        var rnd = new Random(seed);
        var noise = new UkKeyboardNoise(new Random(seed * 7919 + 5));
        // Lines a person could have typed all in lower case: no capital after the first letter (no names, no "I").
        var lowerable = paragraphs.Where(p => p.Length > 20 && !p.Skip(1).Any(char.IsUpper)).ToList();
        var items = new List<ShapeItem>(count);
        int guard = 0;
        while (items.Count < count && guard++ < count * 20)
        {
            string level = PickWeighted(rnd, TortureLevels);
            var blocks = new List<List<TLine>>();
            if (level == "Mixed")
            {
                int n = rnd.Next(3, 6);
                for (int i = 0; i < n; i++) blocks.Add(Block(rnd, PickWeighted(rnd, TortureLevels.Where(l => l.Level is not ("Mixed" or "Long" or "OneWord")).ToArray()), paragraphs, lowerable));
            }
            else blocks.Add(Block(rnd, level, paragraphs, lowerable));

            var cleanLines = new List<string>();
            var noisyLines = new List<string>();
            var keep = new List<string>();
            var ops = new List<string>();
            for (int b = 0; b < blocks.Count; b++)
            {
                if (b > 0 && rnd.Next(2) == 0) { cleanLines.Add(""); noisyLines.Add(""); }   // a blank line between blocks, or not
                foreach (var line in blocks[b])
                {
                    cleanLines.Add(line.Prefix + line.Text);
                    var (noisy, lineOps) = SlipLine(rnd, noise, line);
                    noisyLines.Add(line.Prefix + noisy);
                    ops.AddRange(lineOps);
                    keep.AddRange(line.Keep);
                }
            }
            string clean = string.Join('\n', cleanLines), noisyText = string.Join('\n', noisyLines);
            if (items.Any(i => i.Noisy == noisyText)) continue;
            items.Add(new ShapeItem($"t{seed % 1000:D3}-{items.Count + 1:D3}", clean, noisyText, level, ops, ["torture"])
                { Keep = keep.Where(k => k.Length > 0).Distinct().ToList() });
        }
        return items;
    }

    private static string PickWeighted(Random rnd, (string Level, int Weight)[] table)
    {
        int r = rnd.Next(table.Sum(t => t.Weight));
        foreach (var (level, weight) in table)
        {
            if (r < weight) return level;
            r -= weight;
        }
        return table[0].Level;
    }

    private static TLine Plain(string text) => new(text, SlipMode.Line, []);

    private static List<TLine> Block(Random rnd, string level, IReadOnlyList<string> paragraphs, IReadOnlyList<string> lowerable)
    {
        var lines = new List<TLine>();
        switch (level)
        {
            case "Lines":   // 1 to 4 lines, one line break between them
                for (int i = 0, n = rnd.Next(1, 5); i < n; i++) lines.Add(Plain(Pick(rnd, paragraphs)));
                break;

            case "Paragraphs":   // 2 to 4 paragraphs with one or two blank lines, a greeting and sign-off now and then
                if (rnd.Next(2) == 0) { lines.Add(new(Pick(rnd, Greetings).Replace("{n}", Pick(rnd, Names)), SlipMode.None, [])); lines.Add(Blank()); }
                for (int i = 0, n = rnd.Next(2, 5); i < n; i++)
                {
                    if (i > 0) { lines.Add(Blank()); if (rnd.Next(5) == 0) lines.Add(Blank()); }
                    lines.Add(Plain(Pick(rnd, paragraphs)));
                    if (rnd.Next(3) == 0) lines.Add(Plain(Pick(rnd, paragraphs)));   // a paragraph of two lines
                }
                if (rnd.Next(2) == 0) { lines.Add(Blank()); lines.Add(new(Pick(rnd, SignOffs), SlipMode.None, [])); lines.Add(new(Pick(rnd, Senders), SlipMode.None, [])); }
                break;

            case "Lists":
                lines.Add(new(Pick(rnd, ListIntros), SlipMode.Words, []));
                string[][] styles = [Numbered, NumberedParen, Lettered, LetteredParen, ["- "], ["* "], ["• "], ["\t"]];
                var style = Pick(rnd, styles);
                bool nested = rnd.Next(2) == 0;
                for (int i = 0, n = rnd.Next(2, 6); i < n; i++)
                {
                    string marker = style.Length == 1 ? style[0] : style[i];
                    lines.Add(new(Pick(rnd, ListItems), SlipMode.Words, [], marker));
                    if (nested && rnd.Next(2) == 0)
                    {
                        string sub = Pick(rnd, ["\t- ", "\t* ", "\ta) ", "\ti. ", "    - "]);
                        lines.Add(new(Pick(rnd, ListItems), SlipMode.Words, [], sub));
                        if (rnd.Next(3) == 0) lines.Add(new(Pick(rnd, ListItems), SlipMode.Words, [], "\t" + sub));   // a third level
                    }
                }
                break;

            case "Case":
                for (int i = 0, n = rnd.Next(1, 4); i < n; i++)
                {
                    switch (rnd.Next(4))
                    {
                        case 0: var caps = Pick(rnd, AllCapsLines); lines.Add(new(caps, SlipMode.None, [caps])); break;
                        case 1: lines.Add(new(Pick(rnd, TitleLines), SlipMode.Title, [])); break;
                        default:
                            // All lower case: the app may capitalise the line's first letter (that's the right answer here).
                            string p = Pick(rnd, lowerable.Count > 0 ? lowerable : paragraphs);
                            lines.Add(new(char.ToUpperInvariant(p[0]) + p[1..], SlipMode.Line, []) { LowerFirst = true });
                            break;
                    }
                }
                break;

            case "Foreign":
            {
                string f = Pick(rnd, ForeignSentences);
                switch (rnd.Next(3))
                {
                    case 0:   // an English line, then the other language on its own line
                        lines.Add(new(Pick(rnd, ForeignIntros), SlipMode.Words, []));
                        lines.Add(new(f, SlipMode.None, [f]));
                        if (rnd.Next(2) == 0) lines.Add(Plain(Pick(rnd, paragraphs)));
                        break;
                    case 1:   // the other language first, the English reply after
                        lines.Add(new(f, SlipMode.None, [f]));
                        lines.Add(Plain(Pick(rnd, paragraphs)));
                        break;
                    default:   // both on one line
                        string en = Pick(rnd, paragraphs);
                        lines.Add(new(en + " " + f, SlipMode.Words, [f]));
                        break;
                }
                break;
            }

            case "Accents":
            {
                var (s, k) = Pick(rnd, AccentSentences);
                lines.Add(new(Capitalise(s) + Pick(rnd, [".", "", "!"]), SlipMode.Words, [k]));   // statements: never "?" (the model rightly made "here?" "here.")
                if (rnd.Next(2) == 0) lines.Add(Plain(Pick(rnd, paragraphs)));
                break;
            }

            case "Markdown":
                switch (rnd.Next(3))
                {
                    case 0:
                        string h = Pick(rnd, Headings);
                        lines.Add(new(h, SlipMode.None, [h]));
                        lines.Add(Plain(Pick(rnd, paragraphs)));
                        var (ms, mk) = Pick(rnd, MarkdownSentences);
                        lines.Add(new(Capitalise(ms) + ".", SlipMode.Words, [mk]));
                        break;
                    case 1:
                        string q = Pick(rnd, QuotedReplies);
                        lines.Add(new(q, SlipMode.None, [q]));
                        if (rnd.Next(2) == 0) lines.Add(Blank());
                        lines.Add(Plain(Pick(rnd, paragraphs)));
                        break;
                    default:
                        var (s2, k2) = Pick(rnd, MarkdownSentences);
                        lines.Add(new(Capitalise(s2), SlipMode.Words, [k2]));
                        lines.Add(new(Pick(rnd, ListItems), SlipMode.Words, [], "- "));
                        lines.Add(new(Pick(rnd, ListItems), SlipMode.Words, [], "- "));
                        break;
                }
                break;

            case "Table":
            {
                lines.Add(new(Pick(rnd, TableIntros), SlipMode.Words, []));
                foreach (var row in Pick(rnd, Tables))
                {
                    string r = string.Join('\t', row);
                    lines.Add(new(r, SlipMode.None, [r]));
                }
                if (rnd.Next(2) == 0) lines.Add(Plain(Pick(rnd, paragraphs)));
                break;
            }

            case "Long":
            {
                // One paragraph well past the 390 characters the app reads back from the caret.
                var parts = new List<string>();
                while (string.Join(' ', parts).Length < 500 + rnd.Next(500)) parts.Add(Pick(rnd, paragraphs));
                lines.Add(new(string.Join(' ', parts), SlipMode.Line, []) { Slips = Math.Max(3, string.Join(' ', parts).Split(' ').Length / 15) });
                break;
            }

            case "OneWord":
            {
                string w = Pick(rnd, OneWords);
                lines.Add(new(w, rnd.Next(5) < 3 && w.Length >= 4 ? SlipMode.Words : SlipMode.None, []) { AllWords = true });
                break;
            }

            default:   // "Units"
                for (int i = 0, n = rnd.Next(1, 3); i < n; i++)
                {
                    var keep = new List<string>();
                    string s = Regex.Replace(Pick(rnd, UnitTemplates), @"\{(\w+)\}", m => { string u = Pick(rnd, UnitPools[m.Groups[1].Value]); keep.Add(u); return u; });
                    lines.Add(new(Capitalise(s) + Pick(rnd, [".", "", "."]), SlipMode.Words, keep));
                }
                break;
        }
        return lines;
    }

    private static TLine Blank() => new("", SlipMode.None, []);

    /// <summary>The typed form of a line and the slips made: none where everything must stay, else in plain words only.</summary>
    private static (string Noisy, List<string> Ops) SlipLine(Random rnd, UkKeyboardNoise noise, TLine line)
    {
        var ops = new List<string>();
        string text = line.LowerFirst ? char.ToLowerInvariant(line.Text[0]) + line.Text[1..] : line.Text;
        switch (line.Mode)
        {
            case SlipMode.Line:
                // The user's usual mix over the whole line (it holds nothing that must stay); most lines get some.
                if (rnd.Next(100) >= 75 && line.Slips == 0) return (text, ops);
                var r = noise.ApplyKind(text, "mixed", line.Slips > 0 ? line.Slips : Math.Max(1, text.Split(' ').Length / 12));
                if (r.Noisy.Contains('\n') || r.Noisy.Count(c => c == '\t') != text.Count(c => c == '\t')) return (text, ops);
                // An all-lower-case line stays all lower case when typed: a slip doesn't add a capital.
                if (line.LowerFirst && r.Noisy.Any(char.IsUpper)) return (text, ops);
                ops.AddRange(r.Ops);
                return (r.Noisy, ops);

            case SlipMode.Words or SlipMode.Title:
                // Where the protected text sits: a word inside it is never slipped.
                var guarded = new bool[text.Length];
                foreach (var k in line.Keep)
                    for (int at = text.IndexOf(k, StringComparison.Ordinal); at >= 0; at = text.IndexOf(k, at + 1, StringComparison.Ordinal))
                        for (int i = at; i < at + k.Length; i++) guarded[i] = true;
                int chance = line.AllWords ? 100 : line.Mode == SlipMode.Title ? 30 : 15;
                string pattern = line.Mode == SlipMode.Title ? @"\b[A-Z][a-z]{3,}\b" : @"\b[a-z]{4,}\b|\b[A-Z][a-z]{3,}\b";
                string result = Regex.Replace(text, pattern, m =>
                {
                    if (Enumerable.Range(m.Index, m.Length).Any(i => guarded[i]) || rnd.Next(100) >= chance) return m.Value;
                    // The first letter stays (a capital stays a capital, nothing moves in front of it).
                    string head = m.Value[..1], rest = m.Value[1..];
                    var s = noise.ApplyKind(rest, Pick(rnd, InWord), 1);
                    if (s.Noisy == rest || s.Noisy.Length == 0 || !s.Noisy.All(char.IsLetter) || s.Noisy.Any(char.IsUpper)) return m.Value;
                    ops.AddRange(s.Ops);
                    return head + s.Noisy;
                });
                return (result, ops);

            default:
                return (text, ops);
        }
    }
}
