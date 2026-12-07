using WeCantSpell.Hunspell;

namespace GlobalAutocorrect.Core.Instant;

/// <summary>Hunspell en_GB-ise (1.5, 3.4), or es_ES (D220). Loaded once; checks are thread-safe.</summary>
public sealed class HunspellSpellChecker : ISpellChecker
{
    private readonly WordList _words;
    private readonly bool _everyday;

    /// <param name="everydayWords">D133: also accept the UK everyday word list (English only).</param>
    public HunspellSpellChecker(string dicPath, string affPath, bool everydayWords = true)
    {
        _words = WordList.CreateFromFiles(dicPath, affPath);
        _everyday = everydayWords;
    }

    /// <summary>Loads en_GB-ise.dic/.aff from <paramref name="assetsDir"/>.</summary>
    public static HunspellSpellChecker FromAssets(string assetsDir) =>
        new(Path.Combine(assetsDir, "en_GB-ise.dic"), Path.Combine(assetsDir, "en_GB-ise.aff"));

    /// <summary>D220: es_ES.dic/.aff from <paramref name="assetsDir"/>, or null when the build has none.</summary>
    public static HunspellSpellChecker? SpanishFromAssets(string assetsDir)
    {
        string dic = Path.Combine(assetsDir, "es_ES.dic"), aff = Path.Combine(assetsDir, "es_ES.aff");
        return File.Exists(dic) && File.Exists(aff) ? new(dic, aff, everydayWords: false) : null;
    }

    public bool IsValid(string word)
    {
        if (string.IsNullOrEmpty(word)) return false;
        // Typed apostrophes may be curly; the dictionary uses straight ones.
        return _words.Check(word.Replace('’', '\'')) || (_everyday && GlobalAutocorrect.Core.Text.EverydayWords.Contains(word));   // D133
    }
}
