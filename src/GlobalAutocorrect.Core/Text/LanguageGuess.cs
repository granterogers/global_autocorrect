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
    private static bool OtherWord(Learning.WordList list, string w) => list.Contains(w) && !English.Contains(w) && !Excluded(w);

    /// <summary>Letters and marks English text never needs.</summary>
    private static bool ForeignMark(char c) => c is 'ñ' or 'Ñ' or '¿' or '¡' or 'ß' or 'ã' or 'õ' or 'ç' or 'à' or 'è' or 'ì' or 'ò'
        or 'ù' or 'á' or 'í' or 'ó' or 'ú' or 'â' or 'ê' or 'î' or 'ô' or 'û' or 'ä' or 'ö' or 'ü' or 'Á' or 'É' or 'Í' or 'Ó' or 'Ú';

    /// <summary>D220: the language codes of <see cref="Others"/>, in the same order.</summary>
    private static readonly string[] Codes = ["es", "fr", "pt", "it", "de"];

    /// <summary>D235: the code <see cref="Language"/> gives text in a language with no pack and no list (another script).</summary>
    public const string Unknown = "xx";

    /// <summary>
    /// True when <paramref name="text"/> reads as a language other than English: another language's common words
    /// (or its letters, counted as one word each, at most three) clearly outnumber English ones, with at least two of them.
    /// An "é" alone ("café", "résumé") is not enough.
    /// </summary>
    public static bool IsForeign(string text) => Language(text) is not null;

    /// <summary>D220: <see cref="IsForeign(string)"/>, with the Spanish dictionary as more evidence (see <see cref="Language(string, Instant.ISpellChecker?, Instant.ISpellChecker?)"/>).</summary>
    public static bool IsForeign(string text, Instant.ISpellChecker? spanish, Instant.ISpellChecker? english) => Language(text, spanish, english) is not null;

    /// <summary>
    /// D220: the language <paramref name="text"/> reads as: null for English (or too little to tell), else "es", "fr",
    /// "pt", "it" or "de". Given both dictionaries, a word of four letters or more that Spanish has and English hasn't
    /// ("llames", "tarde", "proyecto", Spanish typed without its accents) counts for Spanish too, but only towards the
    /// two-word rule: a short line still needs one of the common words, so one English typo that happens to be Spanish
    /// can't make a line Spanish.
    /// </summary>
    public static string? Language(string text, Instant.ISpellChecker? spanish = null, Instant.ISpellChecker? english = null) =>
        Language(text, spanish is null ? [] : [LanguagePack.Spanish(spanish, null)], english);

    /// <summary>One language <see cref="Language(string, IReadOnlyList{LanguagePack}, Instant.ISpellChecker?)"/> weighs.</summary>
    private readonly record struct Candidate(string Code, Learning.WordList? List, LanguagePack? Pack);

    /// <summary>
    /// D235: <see cref="Language(string, Instant.ISpellChecker?, Instant.ISpellChecker?)"/> with any number of language
    /// packs: each pack's common words join its language's list (or make a new language), and its dictionary counts as
    /// Spanish's did (D220). The result is a pack's code where a pack is the language ("fr", "pt-BR"). Text mostly in
    /// another script (Cyrillic, Greek) is foreign whatever its words: a pack's code if its dictionary knows them, else
    /// <see cref="Unknown"/>.
    /// </summary>
    public static string? Language(string text, IReadOnlyList<LanguagePack> packs, Instant.ISpellChecker? english)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var tally = new Tally(packs, english);
        tally.Add(text, 0, text.Length);
        return tally.Verdict();
    }

    /// <summary>
    /// D242: what <see cref="Language(string, IReadOnlyList{LanguagePack}, Instant.ISpellChecker?)"/> counts, kept so text
    /// can be added to it a piece at a time: every count is a sum over words (or letters), so a paragraph's tally is its
    /// earlier words' plus the new ones'. The engine asked about the whole paragraph at every word, each time weighing
    /// every word in it with both dictionaries again; the garbage of that grew with the paragraph, and the collections
    /// it caused held the user's keys (user: "typing is still stuck"). Pieces must be cut just after white space, where no
    /// token can run across.
    /// </summary>
    public sealed class Tally
    {
        private readonly IReadOnlyList<LanguagePack> _packs;
        private readonly Instant.ISpellChecker? _english;
        private readonly List<Candidate> _candidates;
        private readonly int[] _common, _dictionary, _known;
        private readonly List<string> _words = [];
        private int _englishCount, _otherScript, _marks;
        private bool _spanishMarks;

        public Tally(IReadOnlyList<LanguagePack> packs, Instant.ISpellChecker? english)
        {
            _packs = packs;
            _english = english;
            _candidates = Candidates(packs);
            _common = new int[_candidates.Count];
            _dictionary = new int[_candidates.Count];
            _known = new int[_candidates.Count];
        }

        private Tally(Tally from)
        {
            _packs = from._packs;
            _english = from._english;
            _candidates = from._candidates;
            _common = (int[])from._common.Clone();
            _dictionary = (int[])from._dictionary.Clone();
            _known = (int[])from._known.Clone();
            _words = [.. from._words];
            (_englishCount, _otherScript, _marks, _spanishMarks) = (from._englishCount, from._otherScript, from._marks, from._spanishMarks);
        }

        /// <summary>A copy, to add to without changing this one.</summary>
        public Tally Copy() => new(this);

        /// <summary>The words counted so far.</summary>
        public int Words => _words.Count;

        /// <summary>Counts <paramref name="text"/>[<paramref name="from"/>..<paramref name="to"/>].</summary>
        public void Add(string text, int from, int to)
        {
            if (to <= from) return;
            string piece = from == 0 && to == text.Length ? text : text[from..to];
            for (int i = 0; i < piece.Length; i++)
            {
                char c = piece[i];
                if (ForeignMark(c)) _marks++;
                if (c is '¿' or '¡' or 'ñ' or 'Ñ') _spanishMarks = true;
            }
            bool dictionaries = _english is not null;
            foreach (var t in Tokeniser.Tokenise(piece))
            {
                if (!t.IsWord) continue;
                string w = t.Text.ToLowerInvariant();
                _words.Add(w);
                bool isEnglish = English.Contains(w);
                if (isEnglish) _englishCount++;
                if (w.Any(ch => char.IsLetter(ch) && ch > '\u024F')) _otherScript++;
                bool excluded = Excluded(w);
                bool tieBreak = Learning.Tunables.LangTieByDictionary.On && w.All(char.IsLetter);
                for (int i = 0; i < _candidates.Count; i++)
                {
                    var cand = _candidates[i];
                    if (tieBreak && cand.Pack is { } kp && kp.Speller.IsValid(w)) _known[i]++;   // D251
                    if ((cand.List is { } list && OtherWord(list, w)) || (cand.Pack is { } p && p.Common.Contains(w) && !isEnglish && !excluded)) _common[i]++;
                    else if (dictionaries && cand.Pack is { } pack && w.Length >= 4 && w.All(char.IsLetter) && !(cand.List?.Contains(w) ?? false)
                             && !pack.Common.Contains(w) && !isEnglish && pack.Speller.IsValid(w) && !_english!.IsValid(w))
                        _dictionary[i]++;
                }
            }
        }

        /// <summary>The language the text counted so far reads as: null for English (or too little to tell).</summary>
        public string? Verdict()
        {
            int words = _words.Count;
            if (_otherScript > 0 && _otherScript * 2 > words && _englishCount <= _otherScript / 3)
            {
                var known = _packs.Select(p => (p.Code, n: _words.Count(w => p.Speller.IsValid(w)))).Where(x => x.n > 0).OrderByDescending(x => x.n).FirstOrDefault();
                return known.Code ?? Unknown;
            }
            int marks = Math.Min(3, _marks);
            int best = -1, bestCount = 0, common = 0;
            bool dictionaries = _english is not null && Learning.Tunables.LangSpanishDictionary.On;
            for (int i = 0; i < _candidates.Count; i++)
            {
                var c = _candidates[i];
                int n = _common[i];
                int all = n + (dictionaries && c.Pack is not null ? _dictionary[i] : 0);
                // D235: a tie goes to a language the user added ("bedankt, tot morgen" with Dutch added: German's list has
                // "morgen", and "morgen" is an English word too, so Dutch had only "bedankt").
                // D251: then to the language whose dictionary knows more of the words: "Le restaurant" with Spanish and French
                // added tied on "le" and went to Spanish (listed first), so "restaurant" became "restaurante".
                if (all > bestCount || (all > 0 && all == bestCount && c.Pack is not null && _candidates[best].Pack is null)
                    || (all > 0 && all == bestCount && c.Pack is not null && _candidates[best].Pack is not null && _known[i] > _known[best]))
                { best = i; bestCount = all; common = n; }
            }
            if (best < 0 && _spanishMarks) best = 0;
            int bonus = bestCount > 0 || _spanishMarks ? marks : 0;
            int foreign = bestCount + bonus;
            // A short line with no English word in it ("Hola Jose,") needs only one. D145: only a short one: a 14-word English
            // line with typos and no common word ("…building pas, email account, adn a desk ear he window.") counted as French.
            bool isForeign = (foreign >= 2 && foreign > _englishCount * Learning.Tunables.LangForeignRatio.Value)
                || (_englishCount == 0 && common + bonus >= 1 && words <= Learning.Tunables.LangShortLineWords.Int);   // D155
            return isForeign && best >= 0 ? _candidates[best].Code : null;
        }
    }

    private static bool Excluded(string w) => w is "a" or "no" or "me" or "come" or "son" or "pan" or "con" or "can" or "die";

    /// <summary>
    /// The brain's lists (Spanish first: it wins a tie, as before), each with its pack where one is loaded, then the packs
    /// of languages without a list.
    /// </summary>
    private static List<Candidate> Candidates(IReadOnlyList<LanguagePack> packs)
    {
        var list = new List<Candidate>(Codes.Length + packs.Count);
        var used = new HashSet<LanguagePack>();
        for (int i = 0; i < Codes.Length; i++)
        {
            var pack = packs.FirstOrDefault(p => p.Code.Split('-')[0] == Codes[i]);
            if (pack is not null) used.Add(pack);
            list.Add(new Candidate(pack?.Code ?? Codes[i], Others[i], pack));
        }
        foreach (var p in packs)
            if (!used.Contains(p)) list.Add(new Candidate(p.Code, null, p));
        return list;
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
    public static int SameLanguageTail(string text, Instant.ISpellChecker? spanish = null, Instant.ISpellChecker? english = null) =>
        SameLanguageTail(text, spanish is null ? [] : [LanguagePack.Spanish(spanish, null)], english);

    /// <summary>D235: <see cref="SameLanguageTail(string, Instant.ISpellChecker?, Instant.ISpellChecker?)"/> with language packs.</summary>
    public static int SameLanguageTail(string text, IReadOnlyList<LanguagePack> packs, Instant.ISpellChecker? english)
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
        string? last = Language(text[starts[^1]..], packs, english);
        int from = starts[^1];
        for (int k = starts.Count - 2; k >= 0; k--)
        {
            string sentence = text[starts[k]..starts[k + 1]];
            string? lang = Language(sentence, packs, english);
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
