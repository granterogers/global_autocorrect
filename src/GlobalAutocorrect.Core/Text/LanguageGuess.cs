namespace GlobalAutocorrect.Core.Text;

/// <summary>
/// D116, user request: "detecting when I'm speaking Spanish ... for now, just ignore any languages that aren't English"
/// (and 1.9: UK English only). Text that reads as another language gets no fixes at all: neither layer touches it and it is
/// not sent to the AI. The test is the words every sentence is full of: "the, and, with" against Spanish "el, que, para",
/// and the same for French, Portuguese, Italian and German, plus letters and marks English never uses (ñ, ¿, ¡, ß, accents).
/// Words that are also English ("a", "no", "me", "come", "son") don't count for the other language. One foreign word in an
/// English sentence ("we had a fiesta") leaves it English.
/// </summary>
public static class LanguageGuess
{
    /// <summary>D175: the brain's "Lang.English".</summary>
    private static Learning.WordList English => Learning.WordLists.English;

    // Each language's most common words that are NOT English words too (D213: brain lists, "Lang.Spanish" and the rest).
    private static readonly Learning.WordList[] Others =
        [Learning.WordLists.Spanish, Learning.WordLists.French, Learning.WordLists.Portuguese, Learning.WordLists.Italian, Learning.WordLists.German];

    /// <summary>A word of <paramref name="list"/>'s language that isn't an English word too ("a", "no", "me", "come" never count).</summary>
    private static bool OtherWord(Learning.WordList list, string w) =>
        list.Contains(w) && !English.Contains(w) && w is not ("a" or "no" or "me" or "come" or "son" or "pan" or "con" or "can" or "die");

    /// <summary>Letters and marks English text never needs.</summary>
    private static bool ForeignMark(char c) => c is 'ñ' or 'Ñ' or '¿' or '¡' or 'ß' or 'ã' or 'õ' or 'ç' or 'à' or 'è' or 'ì' or 'ò'
        or 'ù' or 'á' or 'í' or 'ó' or 'ú' or 'â' or 'ê' or 'î' or 'ô' or 'û' or 'ä' or 'ö' or 'ü' or 'Á' or 'É' or 'Í' or 'Ó' or 'Ú';

    /// <summary>D220: the language codes of <see cref="Others"/>, in the same order.</summary>
    private static readonly string[] Codes = ["es", "fr", "pt", "it", "de"];

    /// <summary>
    /// True when <paramref name="text"/> reads as a language other than English: another language's common words
    /// (or its letters, counted as one word each, at most three) clearly outnumber English ones, with at least two of them.
    /// An "é" alone ("café", "résumé") is not enough.
    /// </summary>
    public static bool IsForeign(string text) => Language(text) is not null;

    /// <summary>D220: <see cref="IsForeign(string)"/>, with the Spanish dictionary as more evidence (see <see cref="Language"/>).</summary>
    public static bool IsForeign(string text, Instant.ISpellChecker? spanish, Instant.ISpellChecker? english) => Language(text, spanish, english) is not null;

    /// <summary>
    /// D220: the language <paramref name="text"/> reads as: null for English (or too little to tell), else "es", "fr",
    /// "pt", "it" or "de". Given both dictionaries, a word of four letters or more that Spanish has and English hasn't
    /// ("llames", "tarde", "proyecto", Spanish typed without its accents) counts for Spanish too, but only towards the
    /// two-word rule: a short line still needs one of the common words, so one English typo that happens to be Spanish
    /// can't make a line Spanish.
    /// </summary>
    public static string? Language(string text, Instant.ISpellChecker? spanish = null, Instant.ISpellChecker? english = null)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var words = Tokeniser.Tokenise(text).Where(t => t.IsWord).Select(t => t.Text.ToLowerInvariant()).ToArray();
        int englishCount = words.Count(English.Contains);
        int marks = Math.Min(3, text.Count(ForeignMark));
        int best = -1, bestCount = 0, common = 0;
        for (int i = 0; i < Others.Length; i++)
        {
            int n = words.Count(w => OtherWord(Others[i], w));
            int all = n + (i == 0 && spanish is not null && english is not null && Learning.Tunables.LangSpanishDictionary.On
                ? words.Count(w => w.Length >= 4 && w.All(char.IsLetter) && !Others[0].Contains(w) && !English.Contains(w) && spanish.IsValid(w) && !english.IsValid(w))
                : 0);
            if (all > bestCount) { best = i; bestCount = all; common = n; }
        }
        bool spanishMarks = text.Any(c => c is '¿' or '¡' or 'ñ' or 'Ñ');
        if (best < 0 && spanishMarks) best = 0;
        int bonus = bestCount > 0 || spanishMarks ? marks : 0;
        int foreign = bestCount + bonus;
        // A short line with no English word in it ("Hola Jose,") needs only one. D145: only a short one: a 14-word English
        // line with typos and no common word ("…building pas, email account, adn a desk ear he window.") counted as French.
        bool isForeign = (foreign >= 2 && foreign > englishCount * Learning.Tunables.LangForeignRatio.Value)
            || (englishCount == 0 && common + bonus >= 1 && words.Length <= Learning.Tunables.LangShortLineWords.Int);   // D155
        return isForeign && best >= 0 ? Codes[best] : null;
    }

    /// <summary>D220: how many of the brain's common English words ("Lang.English") <paramref name="text"/> holds.</summary>
    public static int EnglishWords(string text) =>
        Tokeniser.Tokenise(text).Count(t => t.IsWord && English.Contains(t.Text.ToLowerInvariant()));

    /// <summary>
    /// D220: where the run of sentences at the end of <paramref name="text"/> that share the last one's language starts
    /// (English counted as one language). A message of English and then Spanish sends the model only the part it can
    /// correct; sent whole, Spanish was "corrected" towards English and the edits refused (user's PC: 135 refused in a day).
    /// A sentence too short to tell goes with the one after it.
    /// </summary>
    public static int SameLanguageTail(string text, Instant.ISpellChecker? spanish = null, Instant.ISpellChecker? english = null)
    {
        var starts = new List<int> { 0 };
        for (int i = 0; i < text.Length - 1; i++)
            if (text[i] is '.' or '!' or '?' or '\n' && text[i + 1] is ' ' or '\n' or '\t')
            {
                int j = i + 1;
                while (j < text.Length && char.IsWhiteSpace(text[j])) j++;
                if (j < text.Length && j > starts[^1]) starts.Add(j);
            }
        if (starts.Count == 1) return 0;
        string? last = Language(text[starts[^1]..], spanish, english);
        int from = starts[^1];
        for (int k = starts.Count - 2; k >= 0; k--)
        {
            string sentence = text[starts[k]..starts[k + 1]];
            string? lang = Language(sentence, spanish, english);
            bool unclear = lang is null && EnglishWords(sentence) == 0;
            if (lang != last && !unclear) break;
            from = starts[k];
        }
        return from;
    }

    /// <summary>The sentence of <paramref name="text"/> that holds position <paramref name="at"/> (to the nearest . ! ? or line break).</summary>
    public static string SentenceAt(string text, int at)
    {
        at = Math.Clamp(at, 0, text.Length);
        int s = at, e = at;
        while (s > 0 && text[s - 1] is not ('.' or '!' or '?' or '\n')) s--;
        while (e < text.Length && text[e] is not ('.' or '!' or '?' or '\n')) e++;
        return text[s..Math.Min(text.Length, e + 1)];
    }
}
