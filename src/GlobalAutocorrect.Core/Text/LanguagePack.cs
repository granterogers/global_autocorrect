using GlobalAutocorrect.Core.Instant;

namespace GlobalAutocorrect.Core.Text;

/// <summary>
/// D235 (user: "ideally a person should be able to add whichever language they want"): one language the app can correct
/// beyond English: its Hunspell dictionary, its word frequencies (the suggester, loaded when first used) and its most
/// common words that aren't English words, which tell a sentence in it apart. Spanish ships with the app (D220); every
/// other language is a pack downloaded when the user adds it in Settings (<see cref="LanguageCatalogue"/>).
/// </summary>
public sealed class LanguagePack(string code, string name, ISpellChecker speller, ISuggester? suggester, IReadOnlySet<string> common)
{
    public string Code { get; } = code;
    public string Name { get; } = name;
    public ISpellChecker Speller { get; } = speller;
    public ISuggester? Suggester { get; } = suggester;

    /// <summary>The language's most common words that aren't English (from its frequency list, plus the brain's list).</summary>
    public IReadOnlySet<string> Common { get; } = common;

    /// <summary>D220: Spanish from the shipped dictionary; its common words are the brain's "Lang.Spanish".</summary>
    public static LanguagePack Spanish(ISpellChecker speller, ISuggester? suggester) =>
        new("es", "Spanish", speller, suggester, new HashSet<string>());

    /// <summary>How many of a pack's most frequent words are looked at for <see cref="Common"/>.</summary>
    public const int CommonFromTop = 300;

    /// <summary>
    /// The words of <paramref name="byFrequency"/> (most frequent first) that English never uses: not in the English
    /// dictionary or the brain's "Lang.English", at most <paramref name="take"/> of them, from the first
    /// <see cref="CommonFromTop"/>. French "de", "les", "est" count; "la", "on", "son" (English words too) don't.
    /// </summary>
    public static IReadOnlySet<string> CommonFrom(IEnumerable<string> byFrequency, ISpellChecker english, int take = 150) =>
        byFrequency.Take(CommonFromTop)
            .Select(w => w.ToLowerInvariant())
            .Where(w => w.Length > 0 && !Learning.WordLists.English.Contains(w) && !english.IsValid(w) && w.Any(char.IsLetter))
            .Distinct()
            .Take(take)
            .ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// A downloaded pack: <c>pack.dic</c>, <c>pack.aff</c> and <c>freq.txt</c> ("word count" lines) in
    /// <paramref name="dir"/>. The suggester (tens of MB) is made by <paramref name="suggester"/> when first used (D231).
    /// Null when a file is missing.
    /// </summary>
    public static LanguagePack? Load(string dir, string code, string name, ISpellChecker english, Func<string, ISuggester?>? suggester = null)
    {
        string dic = Path.Combine(dir, "pack.dic"), aff = Path.Combine(dir, "pack.aff"), freq = Path.Combine(dir, "freq.txt");
        if (!File.Exists(dic) || !File.Exists(aff) || !File.Exists(freq)) return null;
        var speller = new HunspellSpellChecker(dic, aff, everydayWords: false);
        var common = CommonFrom(File.ReadLines(freq).Take(CommonFromTop).Select(l => l.Split(' ')[0]), english);
        return new LanguagePack(code, name, speller, suggester?.Invoke(freq), common);
    }
}
