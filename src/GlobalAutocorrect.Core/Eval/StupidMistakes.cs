using GlobalAutocorrect.Core.Text;

namespace GlobalAutocorrect.Core.Eval;

/// <summary>One mistake a person would call stupid, with what it was (the eval's own synthetic text, never the user's).</summary>
public sealed record StupidMistake(string Kind, string Detail);

/// <summary>
/// D132, user: "I wouldn't be comfortable releasing this because there's just too many stupid mistakes". Misses are one
/// thing; these are the mistakes that make a person stop trusting the app, judged on the real model's output for a
/// message: capitals nobody typed, a word repeated, a "?" or "!" from nowhere, a correct word changed, a name, number,
/// time or link changed, text lost or added. The real-use gate allows none of them.
/// </summary>
public static class StupidMistakes
{
    public static IReadOnlyList<StupidMistake> Find(string noisy, string clean, string output, IReadOnlyList<string>? keep = null)
    {
        var found = new List<StupidMistake>();
        int Marks(string s) => s.Count(c => c is '?' or '!');
        if (Marks(output) > Math.Max(Marks(noisy), Marks(clean)))
            found.Add(new("added-?!", $"{Marks(noisy)} typed, {Marks(output)} after"));

        var n = Scorer.Words(noisy);
        var c = Scorer.Words(clean);
        var o = Scorer.Words(output);
        // D195: the first word of each line of the output: a capital there is a sentence start ("hi james" -> "Hi James").
        var lineStarts = new HashSet<int>();
        // D211: after a list marker ("a)", "1.", "-", "(ii)") too: an item's first word is where a line's would be.
        { int at = 0; foreach (var line in output.Split('\n')) { var ws = Scorer.Words(line); if (ws.Count > 0) { lineStarts.Add(at); if (ws.Count > 1 && System.Text.RegularExpressions.Regex.IsMatch(ws[0], @"^([-*•]|\d{1,3}[.)]|[a-zA-Z][.)]|\((?:[ivxlc]+|\d{1,3}|[a-z])\))$")) lineStarts.Add(at + 1); } at += ws.Count; } }
        static string Core(string w) => new(w.Where(char.IsLetterOrDigit).ToArray());
        static bool AllCaps(string w) { string l = new(w.Where(char.IsLetter).ToArray()); return l.Length >= 2 && l.All(char.IsUpper); }

        var typedCaps = n.Concat(c).Where(AllCaps).Select(Core).ToHashSet(StringComparer.Ordinal);
        foreach (var w in o.Where(AllCaps).Select(Core).Where(w => !typedCaps.Contains(w)).Distinct())
            found.Add(new("capitals", w));

        static HashSet<string> Doubles(IReadOnlyList<string> ws) =>
            Enumerable.Range(1, Math.Max(0, ws.Count - 1)).Where(i => Core(ws[i]).Length > 0 && string.Equals(Core(ws[i]), Core(ws[i - 1]), StringComparison.OrdinalIgnoreCase))
                .Select(i => Core(ws[i]).ToLowerInvariant()).ToHashSet();
        var allowedDoubles = Doubles(c);
        foreach (var d in Doubles(o).Where(d => !allowedDoubles.Contains(d) && !Doubles(n).Contains(d)))
            found.Add(new("repeated-word", d));

        foreach (var k in keep ?? [])
            if (!output.Contains(k, StringComparison.Ordinal)) found.Add(new("protected-changed", k));

        // A word that was already right, changed (a "false edit", 4.5): aligned the way the eval scores messages.
        var cn = SequenceAligner.Align(c, n, WordDiff.PairCost);
        var co = SequenceAligner.Align(c, o, WordDiff.PairCost);
        var rightBefore = new bool[c.Count];
        foreach (var u in cn) if (u.ACount == 1 && u.BCount == 1) rightBefore[u.AStart] = c[u.AStart] == n[u.BStart];
        foreach (var u in co)
        {
            if (u.ACount == 1 && u.BCount == 1 && rightBefore[u.AStart] && c[u.AStart] != o[u.BStart] && !Acceptable(c[u.AStart], o[u.BStart], u.BStart > 0 ? o[u.BStart - 1] : null, lineStarts.Contains(u.BStart)))
                found.Add(new("correct-word-changed", $"{c[u.AStart]} -> {o[u.BStart]}"));
            else if (u.ACount > u.BCount && Enumerable.Range(u.AStart, u.ACount).Any(i => rightBefore[i]))   // dropped, or run together
                found.Add(new("word-lost", string.Join(' ', c.Skip(u.AStart).Take(u.ACount))));
        }
        if (o.Count > Math.Max(n.Count, c.Count) + 1) found.Add(new("text-added", $"{n.Count} words typed, {o.Count} after"));
        return found;
    }

    /// <summary>
    /// D133: not stupid, ordinary correct writing: a comma (or other pause mark) added after a word ("Ok see you" → "Ok,
    /// see you"), and a capital at the start of a sentence, after the writer's own ".", "?" or "!". The letters are the
    /// same; anything else that changes a correct word still counts.
    /// </summary>
    private static bool Acceptable(string was, string now, string? before, bool lineStart = false)
    {
        string Letters(string s) => new(s.Where(char.IsLetterOrDigit).ToArray());
        if (Letters(was) != Letters(now) && !string.Equals(Letters(was), Letters(now), StringComparison.OrdinalIgnoreCase)) return false;
        bool sameCase = Letters(was) == Letters(now);
        // D195: a mark the writer typed can be dropped ("Thanks," → "Thanks"), leaving "now" the shorter one: not "added".
        bool onlyPauseAdded = now.Length >= was.Length && now.StartsWith(was.TrimEnd(',', ';', ':'), StringComparison.Ordinal) && now[was.Length..].All(ch => ch is ',' or ';' or ':');
        if (sameCase) return onlyPauseAdded;
        bool sentenceStart = lineStart || before is { Length: > 0 } && before[^1] is '.' or '?' or '!';
        return sentenceStart && char.IsLower(was[0]) && char.IsUpper(now[0]) && was[1..] == now[1..];
    }
}
