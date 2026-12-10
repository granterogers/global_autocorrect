using GlobalAutocorrect.Core.Text;

namespace GlobalAutocorrect.Core.Instant;

/// <summary>
/// The instant layer (4.3): fixes an obviously misspelt word as soon as it is finished, with no AI (4.3.b).
/// Anything less than certain is left for the AI layer (4.3.d).
/// </summary>
public sealed class InstantCorrector(ISpellChecker speller, ISuggester suggester, Func<string, bool> isPersonalWord)
{
    /// <summary>4.3.c: distance 2 is only taken when the top candidate is this many times more frequent than the next.</summary>
    public double Distance2FrequencyRatio { get; init; } = 10;

    /// <summary>
    /// D23: at distance 1, candidates are ranked by frequency × how likely that slip is on a UK keyboard, and the winner
    /// must beat the next by this factor. "bookk" → "book" (doubled key) is clear; "ofr" → "of" or "for" is not, so it
    /// goes to the AI, which can use the context (4.3.d).
    /// </summary>
    public double Distance1ScoreRatio { get; init; } = 4;

    /// <summary>
    /// D220: the Spanish instant layer (es_ES dictionary and frequencies). The brain's English lists (Instant.Fixes,
    /// Instant.Leave) and English contractions don't apply; a word typed without its accent ("tambien") gets it back
    /// when that is the only word it can be.
    /// </summary>
    public bool Spanish { get => Language == "es"; init => Language = value ? "es" : "en"; }

    /// <summary>
    /// D235: the language this layer corrects ("en", "es", or a pack's code). Any language but English works as
    /// <see cref="Spanish"/> did: none of the English lists, and accents put back where only one word fits.
    /// </summary>
    public string Language { get; init; } = "en";

    private bool Foreign => Language != "en";

    /// <param name="previousWord">The word just before, if only a space separates them: "s andwich" is a misplaced space.</param>
    /// <returns>The replacement word, or null to leave the word alone.</returns>
    /// <param name="names">D92: names the app shows near the field; a slip of one of them becomes that name.</param>
    public string? TryCorrect(string word, bool isSentenceStart, string? previousWord = null, IReadOnlyList<string>? names = null)
    {
        if (previousWord is not null && speller.IsValid(previousWord + word)) return null;   // D27: leave the space to the AI
        // 4.3.c, in order: valid, personal, capitalised mid-sentence, digits, URL/email/code-like.
        if (word.Length < 2) return null;
        // D236: the user's own rules, taught on this PC, before anything else (a real word too: "Hose" → "Jose").
        if (Feedback.PersonalRules.Active.Keeps(word)) return null;
        if (!Foreign && Feedback.PersonalRules.Active.TryFix(word, out var taught)) return MatchCase(word, taught);
        if (Learning.WordLists.NeverChange.Contains(word)) return null;   // D175
        if (speller.IsValid(word)) return null;
        if (isPersonalWord(word)) return null;
        // D175: the brain's own fixes and the words it leaves to the AI, for words the dictionary doesn't know.
        if (!Foreign && Learning.WordLists.InstantLeave.Contains(word)) return null;
        // D213 (the torture set: "résumé" became "resume", "café" "cafe"): a letter with an accent is typed on purpose
        // (AltGr, a long press, a paste). The word is left to the AI, which sees the sentence and keeps accents (EditRules).
        if (Learning.Tunables.InstantKeepAccents.On && word.Any(c => char.IsLetter(c) && c > 'z')) return null;
        if (!Foreign && Learning.WordLists.InstantFixes.TryGet(word, out var listed)) return MatchCase(word, listed);
        // D96: "THe", "WHen", "LOndon": Shift held into the second letter. Not a word as typed, a word with one capital.
        // ("IT" is a word, so it was returned above: the AI decides it from the context.)
        if (Learning.Tunables.InstantHeldShift.On && word.Length >= 3 && Capitals.HeldShift(word) is { } meant
            && (speller.IsValid(meant) || speller.IsValid(meant.ToLowerInvariant()))) return meant;
        // D247: "vBest" → "Best": the stray key before the capital goes, when what is left is a word as it stands.
        if (Tokeniser.StrayKeyBeforeCapital(word)) return speller.IsValid(word[1..]) ? word[1..] : null;
        if (names is { Count: > 0 } && Learning.Tunables.InstantNames.On)
        {
            if (names.Contains(word, StringComparer.OrdinalIgnoreCase)) return null;   // a name on screen is not a typo
            if (NameFix.For(word, names, speller.IsValid) is { } name) return name;     // D92, before "capitalised: leave it"
        }
        if (char.IsUpper(word[0]) && !isSentenceStart) return null;
        if (word.Any(char.IsDigit)) return null;
        if (Tokeniser.Tokenise(word) is not [{ IsWord: true, IsProtected: false } t] || t.Length != word.Length) return null;

        string lower = word.ToLowerInvariant();
        // D220: "tambien" → "también", "despues" → "después", "manana" → "mañana": the accent or tilde left out, when that
        // is the only word it can be. Before the split check: Spanish has so many short words that "des pues" is two.
        if (Foreign && suggester.Lookup(lower, 10).Where(c => c.Word != lower && StripAccents(c.Word) == lower).Select(c => c.Word).ToArray() is [var accented]
            && speller.IsValid(accented))
            return MatchCase(word, accented);
        // A run-together pair ("ifyou", "thebreakdown") is a missing space, which the AI fixes (4.4.c). Don't
        // "correct" it by deleting letters.
        // D68: also as typed, so a missed space before "I'm", "I'll", "I've" is seen ("whenI'm" became "when's"):
        // the dictionary only has those with a capital I.
        if (SplitsIntoTwoWords(lower) || SplitsIntoTwoWords(word)) return null;

        // D172 (stress: "wasnt" became "want", "weve" "were", "im" "in", "shes" "she"): a word that is a contraction with its
        // apostrophe left out is that contraction, whatever a letter dropped would give. "dont" is a word here, so
        // this only reaches the ones that are not.
        if (!Foreign && Learning.Tunables.InstantContractions.On && WithApostrophe(lower) is { } contraction) return MatchCase(word, contraction);

        var candidates = suggester.Lookup(lower, 10);
        if (candidates.Count == 0 || candidates[0].Word == lower) return null;

        string? pick = candidates[0].Distance switch
        {
            1 => PickDistance1(lower, candidates.Where(c => c.Distance == 1).ToArray()),
            2 => candidates.Count < 2 || candidates[1].Distance > 2 || candidates[0].Frequency >= Distance2FrequencyRatio * candidates[1].Frequency
                ? candidates[0].Word : null,   // 4.3.c exactly
            _ => null,
        };
        // The candidate must itself be valid en_GB-ise, so the instant layer can never Americanise (3.4).
        if (pick is null || !speller.IsValid(pick)) return null;   // 4.3.d
        // D140 (stress runs: "weh" → "we" meant "when", "Yi" → "I" meant "Hi", in every editor): a letter dropped to leave
        // a word of one or two letters is a guess between very different words; only frequency picked the short one. The
        // AI, which sees the sentence, decides those about a second later.
        if (pick.Length < lower.Length && pick.Length <= Learning.Tunables.InstantShortPickMaxLength.Int) return null;   // D155
        return MatchCase(word, pick);
    }

    /// <summary>D220: the word without accents or the tilde ("también" → "tambien", "mañana" → "manana").</summary>
    private static string StripAccents(string w)
    {
        var d = w.Normalize(System.Text.NormalizationForm.FormD);
        var sb = new System.Text.StringBuilder(d.Length);
        foreach (char c in d)
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark) sb.Append(c);
        return sb.ToString().Normalize(System.Text.NormalizationForm.FormC);
    }

    /// <summary>D204: what follows the apostrophe in a contraction ("wasn't", "it's", "we're", "I've", "you'll", "I'd", "I'm", "o'clock").</summary>
    private static readonly HashSet<string> ContractionEndings = new(StringComparer.Ordinal) { "t", "s", "re", "ve", "ll", "d", "m", "clock" };

    /// <summary>D172: the one word made by adding an apostrophe ("wasnt" → "wasn't", "im" → "I'm"), or null.</summary>
    private string? WithApostrophe(string lower)
    {
        if (lower.Length < 2 || lower.Length > 8) return null;
        string? found = null;
        for (int i = 1; i < lower.Length; i++)
        {
            string c = lower[..i] + "'" + lower[i..];
            // D204 (stress fuzzer: "oer", meant "over", became "o'er"): only a real contraction's ending, not the poetic
            // words the dictionary also has ("o'er", "ne'er", "e'er").
            if (!ContractionEndings.Contains(lower[i..])) continue;
            if (lower[0] == 'i' && i == 1 && speller.IsValid("I" + c[1..])) c = "I" + c[1..];   // the dictionary has "I'm", not "i'm"
            else if (!speller.IsValid(c)) continue;
            if (found is not null) return null;   // two readings: the AI decides
            found = c;
        }
        return found;
    }

    private string? PickDistance1(string typed, SpellSuggestion[] d1)
    {
        var scored = d1.Select(c => (c.Word, Score: c.Frequency * TypoChannel.Likelihood(typed, c.Word)))
                       .OrderByDescending(x => x.Score).ToArray();
        if (scored.Length == 1 || scored[0].Score >= Distance1ScoreRatio * scored[1].Score) return scored[0].Word;
        return null;
    }

    private bool SplitsIntoTwoWords(string w)
    {
        for (int i = 1; i < w.Length; i++)
        {
            string left = w[..i], right = w[i..];
            if (IsWordPart(left) && IsWordPart(right)) return true;
        }
        return false;
    }

    private bool IsWordPart(string s) => (s.Length >= 2 || s is "a" or "i") && speller.IsValid(s);

    /// <summary>Keeps the user's capitalisation pattern: "Teh" → "The", "TEH" → "THE".</summary>
    public static string MatchCase(string original, string replacement)
    {
        if (original.Length > 1 && original.All(c => !char.IsLetter(c) || char.IsUpper(c)))
            return replacement.ToUpperInvariant();
        if (char.IsUpper(original[0]))
            return char.ToUpperInvariant(replacement[0]) + replacement[1..];
        return replacement;
    }
}
