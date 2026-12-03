using System.Text.Json.Serialization;

namespace GlobalAutocorrect.DataGen;

/// <summary>A generated message: an eval item plus where its slips were aimed (D195). Readers ignore "focus".</summary>
public sealed record ShapeItem(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("clean")] string Clean,
    [property: JsonPropertyName("noisy")] string Noisy,
    [property: JsonPropertyName("level")] string Level,
    [property: JsonPropertyName("ops")] IReadOnlyList<string> Ops,
    [property: JsonPropertyName("focus")] IReadOnlyList<string> Focus)
{
    /// <summary>D209: text that must come out exactly as typed (links, prices, codes...); the eval's stupid-mistake check.</summary>
    [JsonPropertyName("keep")] public IReadOnlyList<string> Keep { get; init; } = [];
}

/// <summary>
/// D195 (user, 2026-12-01: "why am I still discovering bugs?"): every test message was one line of about 15 words, with
/// no greeting on its own line, no sign-off, no chat burst, so "Best Wihes," could never be tested. This writes messages in
/// the shapes people type (emails with a greeting line, paragraphs and a sign-off; bursts of chat lines; lists; one-line
/// replies; a sign-off alone) and aims slips where the old sets never put them: greeting and sign-off words, capitalised
/// words, two-letter words ("en email"). Paragraphs come only from the tuning set, never the holdout (6.1). Each seed
/// gives a new set, so a nightly run with the date as seed types messages nobody has tuned against.
/// </summary>
public static partial class Shapes
{
    private static readonly string[] Names =
    [
        "Sarah", "James", "Emma", "Tom", "Priya", "Mohammed", "Olivia", "Jack", "Chloe", "Daniel", "Aisha", "Liam",
        "Hannah", "Ben", "Sophie", "Ryan", "Megan", "Oliver", "Lucy", "Adam", "Grace", "Josh", "Zara", "Harry",
    ];

    private static readonly string[] Senders = ["Sam", "Alex", "Jo", "Chris", "Kate", "Matt"];

    private static readonly string[] Greetings =
    [
        "Hi {n},", "Hello {n},", "Hey {n},", "Dear {n},", "Morning {n},", "Afternoon {n},", "Hi {n}", "{n},",
        "Hi all,", "Hello everyone,", "Hi team,", "Good morning,", "Good afternoon,", "Hi both,",
    ];

    private static readonly string[] SignOffs =
    [
        "Best wishes,", "Kind regards,", "Many thanks,", "Thanks,", "Cheers,", "Best,", "Regards,", "Speak soon,",
        "Thanks again,", "All the best,", "Warm regards,", "Thank you,", "Best regards,", "Thanks so much,",
    ];

    private static readonly string[] ChatLines =
    [
        "ok thanks", "sounds good", "on my way", "yes please", "no worries", "will do", "can you send it over?",
        "running five minutes late", "great, see you then", "just checking you got my email", "thanks for that",
        "let me know when you're free", "I'll have a look now", "can we do tomorrow instead?", "that works for me",
        "sorry, only just seen this", "brilliant, thank you", "what time suits you?", "I'm in a meeting until three",
        "have you got a minute?", "perfect", "nearly there", "I'll call you after lunch", "did you see the latest version?",
        "happy to help", "who else is coming?", "back at my desk now", "could you check the numbers again?",
        "I think so, yes", "not yet, will chase", "that's really helpful", "I'll book the room", "is the link working for you?",
        "makes sense", "fingers crossed", "thanks, that's sorted", "can you share your screen?", "send me the details please",
        "I've just pushed the changes", "let's catch up next week", "the train is delayed again", "on the call now",
        "where are we meeting?", "I'll bring the laptop", "agreed", "quick question about the invoice",
        "do you want me to forward it?", "it should be there now", "sorry, wrong chat", "have a good weekend",
    ];

    private static readonly string[] ListIntros =
    [
        "A few things for tomorrow:", "Quick update:", "Shopping list:", "Before Friday:", "Agenda for the call:",
        "Things to bring:", "Next steps:", "Notes from today:",
    ];

    private static readonly string[] ListItems =
    [
        "check the budget figures", "book the meeting room", "send the slides to everyone", "milk and bread",
        "call the supplier about the delay", "update the project plan", "confirm the delivery date", "print the agenda",
        "order more paper for the printer", "reply to the customer email", "chase the outstanding invoices",
        "review the draft contract", "tidy the shared drive", "plan the team lunch", "renew the parking permit",
        "fix the broken link on the website", "ask about the holiday rota", "water the plants in the office",
        "collect the parcel from reception", "sign the expenses form", "test the new laptop", "share the photos from the event",
    ];

    private static readonly string[] ShortLines =
    [
        "Thanks!", "Will do.", "Sounds great.", "See you soon.", "Happy Friday!", "Good luck today.", "Love it.",
        "Perfect, thank you.", "No problem.", "Speak later.", "Great news!", "Thank you so much.", "Brilliant.",
        "Absolutely.", "Lovely, thanks.", "Congratulations!", "Safe travels.", "Get well soon.", "Welcome aboard!",
    ];

    /// <summary>Two-letter words a slip can turn them into and still be a word, so never a slip target result.</summary>
    private static readonly HashSet<string> TwoLetterWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "i", "am", "an", "as", "at", "be", "by", "do", "go", "he", "hi", "if", "in", "is", "it", "me", "my", "no", "of",
        "oh", "ok", "on", "or", "so", "to", "up", "us", "we", "ah", "eh", "ex", "ha", "lo", "ma", "mi", "mu", "nu", "ow",
        "ox", "pa", "pi", "re", "ti", "uh", "um", "xi", "ye", "yo", "id", "ad", "ab", "ax", "em", "en", "er", "es", "et",
        "hm", "mm", "od", "oe", "om", "op", "os", "oi", "ou", "un", "ut", "ya", "yu",
    };

    private static readonly string[] InWord = ["neighbour", "drop", "double", "swap", "insert"];

    public static List<ShapeItem> Generate(IReadOnlyList<string> paragraphs, int seed, int count)
    {
        var rnd = new Random(seed);
        var noise = new UkKeyboardNoise(new Random(seed * 7919 + 1));
        var items = new List<ShapeItem>(count);
        int guard = 0;
        while (items.Count < count && guard++ < count * 20)
        {
            string level = Roll(rnd) switch { < 40 => "Email", < 65 => "Chat", < 77 => "Short", < 89 => "List", _ => "SignOff" };
            var lines = level switch
            {
                "Email" => Email(rnd, paragraphs),
                // The app capitalises a line's first letter (as "hi james" -> "Hi James"), so that's the right answer; the
                // lines are typed in lower case, as people type chat (the "lowercase" slip of the other sets).
                "Chat" => Enumerable.Range(0, rnd.Next(2, 6)).Select(_ => Capitalise(Pick(rnd, ChatLines))).Distinct().ToList(),
                "Short" => [Pick(rnd, ShortLines)],
                "List" => [Pick(rnd, ListIntros), .. Enumerable.Range(0, rnd.Next(2, 5)).Select(_ => "- " + Pick(rnd, ListItems)).Distinct()],
                _ => [Pick(rnd, SignOffs), Pick(rnd, Senders)],
            };
            var (noisy, ops, focus) = Slip(rnd, noise, lines, level);
            string clean = string.Join('\n', lines);
            if (noisy == clean || items.Any(i => i.Noisy == noisy)) continue;
            items.Add(new ShapeItem($"s{seed % 1000:D3}-{items.Count + 1:D3}", clean, noisy, level, ops, focus));
        }
        return items;
    }

    private static int Roll(Random rnd) => rnd.Next(100);

    // ---- D209: hard content for the real model ------------------------------------------------------------------------

    private static readonly string[] Specials =
    [
        "https://example.com/report", "www.example.org/news", "sam@example.co.uk", "help@shop.example.com", "£12.50", "$300",
        "€45", "10:30", "9.30am", "3rd June", "14/07/2026", "2,500", "50%", "ASAP", "URGENT", "FYI", "🙂", "👍", "🎉",
        "\"great\"", "(see below)", "[draft]", "user_id", "#teamwork", "@Sarah", "v2.4", "Q3", "e.g.", "N/A", "TODO:", "&",
        "SKU-4471", "PO 88213", "Flat 2B", "M1 4BT", "07700 900123",
    ];

    private static readonly string[] ListPrefixes = ["1. ", "2. ", "3. ", "a) ", "b) ", "(i) ", "(ii) ", "\t- ", "\t\t- ", "\t1. ", "- ", "* ", "• "];

    /// <summary>
    /// D209 (user: "brutal stress testing... accuracy, predictability"): messages full of what must not be touched (links,
    /// emails, prices, times, dates, codes, capitals, emoji, quotes, brackets, hashtags, mentions) in prose and in numbered,
    /// lettered and nested lists, with the user's usual slips in the plain words. Every special left as typed goes in
    /// "keep", which the eval's stupid-mistake check holds the model to.
    /// </summary>
    public static List<ShapeItem> GenerateRich(IReadOnlyList<string> paragraphs, int seed, int count)
    {
        var rnd = new Random(seed);
        var noise = new UkKeyboardNoise(new Random(seed * 7919 + 3));
        var items = new List<ShapeItem>(count);
        int guard = 0;
        while (items.Count < count && guard++ < count * 20)
        {
            string level = rnd.Next(2) == 0 ? "Specials" : "Lists";
            var lines = new List<string>();
            var specials = new List<string>();
            string WithSpecials(string text, int n)
            {
                var words = text.Split(' ').ToList();
                for (int i = 0; i < n; i++)
                {
                    string sp = Pick(rnd, Specials);
                    specials.Add(sp);
                    words.Insert(1 + rnd.Next(Math.Max(1, words.Count - 1)), sp);
                }
                return string.Join(' ', words);
            }
            if (level == "Specials")
            {
                int n = rnd.Next(1, 3);
                for (int i = 0; i < n; i++) lines.Add(WithSpecials(Pick(rnd, paragraphs), 1 + rnd.Next(3)));
            }
            else
            {
                lines.Add(Pick(rnd, ListIntros));
                int n = rnd.Next(2, 5);
                for (int i = 0; i < n; i++) lines.Add(Pick(rnd, ListPrefixes) + WithSpecials(Pick(rnd, ListItems), rnd.Next(2)));
            }
            var ops = new List<string>();
            var noisyLines = new List<string>();
            foreach (var line in lines)
            {
                if (line.Split(' ').Length < 4 || rnd.Next(100) >= 70) { noisyLines.Add(line); continue; }
                var r = noise.ApplyKind(line, "mixed", Math.Max(1, line.Split(' ').Length / 10));
                // Only slips in plain words: a slip that touched a special, a prefix or a line break is undone.
                bool touched = specials.Any(sp => line.Contains(sp, StringComparison.Ordinal) && !r.Noisy.Contains(sp, StringComparison.Ordinal))
                               || r.Noisy.Contains('\n') || ListPrefixes.Any(px => line.StartsWith(px, StringComparison.Ordinal) && !r.Noisy.StartsWith(px, StringComparison.Ordinal));
                noisyLines.Add(touched ? line : r.Noisy);
                if (!touched) ops.AddRange(r.Ops);
            }
            string clean = string.Join('\n', lines), noisy = string.Join('\n', noisyLines);
            if (noisy == clean || items.Any(i => i.Noisy == noisy)) continue;
            items.Add(new ShapeItem($"x{seed % 1000:D3}-{items.Count + 1:D3}", clean, noisy, level, ops, ["rich"]) { Keep = specials.Distinct().ToList() });
        }
        return items;
    }

    private static string Capitalise(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    private static T Pick<T>(Random rnd, IReadOnlyList<T> list) => list[rnd.Next(list.Count)];

    /// <summary>Greeting line, a blank line, 1–3 paragraphs each followed by a blank line, sign-off, sender.</summary>
    private static List<string> Email(Random rnd, IReadOnlyList<string> paragraphs)
    {
        var lines = new List<string> { Pick(rnd, Greetings).Replace("{n}", Pick(rnd, Names)), "" };
        int n = rnd.Next(1, 4);
        for (int i = 0; i < n; i++) { lines.Add(Pick(rnd, paragraphs)); lines.Add(""); }
        if (rnd.Next(4) != 0) { lines.Add(Pick(rnd, SignOffs)); lines.Add(Pick(rnd, Senders)); }
        else lines.RemoveAt(lines.Count - 1);
        return lines;
    }

    /// <summary>
    /// Aims slips: the greeting's first word and the sign-off's words (capitalised, short lines), a two-letter word in
    /// the text ("an" → "en"), and the user's usual mix on longer lines. Names and the sender's name are never slipped:
    /// leaving a name alone is right, so a slip there would be a test of guessing.
    /// </summary>
    private static (string Noisy, List<string> Ops, List<string> Focus) Slip(Random rnd, UkKeyboardNoise noise, List<string> lines, string level)
    {
        var outLines = lines.ToList();
        var ops = new List<string>();
        var focus = new List<string>();
        bool Chance(int pct) => rnd.Next(100) < pct;
        if (level == "Chat")
            for (int l = 0; l < outLines.Count; l++)
                if (outLines[l].Length > 0 && char.IsUpper(outLines[l][0]) && !outLines[l].StartsWith("I ", StringComparison.Ordinal) && !outLines[l].StartsWith("I'", StringComparison.Ordinal))
                { outLines[l] = char.ToLowerInvariant(outLines[l][0]) + outLines[l][1..]; ops.Add("lowercase"); }

        void SlipWord(int line, int wordIndex, string tag)
        {
            var words = outLines[line].Split(' ');
            string w = words[wordIndex];
            int letters = w.TakeWhile(char.IsLetter).Count();
            if (letters < 3) return;
            string core = w[..letters], tail = w[letters..];
            var r = noise.ApplyKind(core, Pick(rnd, InWord), 1);
            if (r.Noisy == core || r.Noisy.Length == 0 || !char.IsLetter(r.Noisy[0])) return;
            words[wordIndex] = r.Noisy + tail;
            outLines[line] = string.Join(' ', words);
            ops.AddRange(r.Ops);
            focus.Add(tag);
        }

        if (level == "Email")
        {
            if (Chance(30)) SlipWord(0, 0, "greeting");
            int signOff = lines.FindIndex(l => SignOffs.Contains(l));
            if (signOff >= 0 && Chance(55)) SlipWord(signOff, rnd.Next(outLines[signOff].Split(' ').Length), "signoff");
        }
        else if (level == "SignOff") SlipWord(0, rnd.Next(outLines[0].Split(' ').Length), "signoff");
        else if (level == "Short") SlipWord(0, rnd.Next(outLines[0].Split(' ').Length), "short-line");

        // A two-letter word typed one letter wrong ("en email"), into a non-word only.
        if (level is "Email" or "Chat" or "List" && Chance(35))
        {
            var spots = new List<(int Line, int Word)>();
            for (int l = 0; l < outLines.Count; l++)
            {
                var ws = outLines[l].Split(' ');
                for (int i = 0; i < ws.Length; i++)
                    if (ws[i].Length == 2 && ws[i].All(char.IsLower) && TwoLetterWords.Contains(ws[i])) spots.Add((l, i));
            }
            if (spots.Count > 0)
            {
                var (l, i) = Pick(rnd, spots);
                var ws = outLines[l].Split(' ');
                for (int tries = 0; tries < 10; tries++)
                {
                    int at = rnd.Next(2);
                    char c = rnd.Next(2) == 0 && UkKeyboardNoise.NeighboursOf(ws[i][at]).Length > 0
                        ? Pick(rnd, UkKeyboardNoise.NeighboursOf(ws[i][at]).ToCharArray())
                        : Pick(rnd, "aeiou".ToCharArray());
                    string slip = at == 0 ? c + ws[i][1..] : ws[i][..1] + c;
                    if (TwoLetterWords.Contains(slip)) continue;
                    ws[i] = slip;
                    outLines[l] = string.Join(' ', ws);
                    ops.Add("short-word");
                    focus.Add("two-letter");
                    break;
                }
            }
        }

        // The usual mix on lines of five words or more (paragraphs, chat lines, list items).
        for (int l = 0; l < outLines.Count; l++)
        {
            if (outLines[l].Split(' ').Length < 5 || !Chance(level == "Email" ? 60 : 40)) continue;
            int k = Math.Max(1, outLines[l].Split(' ').Length / 14);
            var r = noise.ApplyKind(outLines[l], "mixed", k);
            if (r.Noisy.Contains('\n')) continue;
            outLines[l] = r.Noisy;
            ops.AddRange(r.Ops);
            focus.Add("text");
        }
        return (string.Join('\n', outLines), ops, focus);
    }
}
