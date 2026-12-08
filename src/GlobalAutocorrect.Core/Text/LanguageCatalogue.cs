namespace GlobalAutocorrect.Core.Text;

/// <summary>
/// D235: a language a user can add in Settings. <paramref name="Npm"/> is the Hunspell dictionary (wooorm/dictionaries on
/// npm, with its licence), <paramref name="Corpus"/> the Leipzig Corpora Collection corpus (CC BY 4.0) its word
/// frequencies are counted from. Both are fetched and packed by <c>.github/workflows/languages.yml</c>, never by the app.
/// </summary>
public sealed record LanguageInfo(string Code, string Name, string Native, string Npm, string Corpus)
{
    /// <summary>The code of the brain's hand-made common-word list for this language ("pt" for "pt-BR").</summary>
    public string Family => Code.Split('-')[0];
}

public static class LanguageCatalogue
{
    /// <summary>The release that carries the packs, one zip per language plus <c>languages.json</c> (sizes, SHA-256).</summary>
    public const string ReleaseTag = "languages-1";

    /// <summary>
    /// Every language on offer. Spanish ships with the app (D220); the rest are packs of about 1 MB to download.
    /// Chosen where both a maintained Hunspell dictionary and a Leipzig corpus of 300,000 sentences or more exist
    /// (Welsh and Irish have no corpus there yet).
    /// </summary>
    public static IReadOnlyList<LanguageInfo> All { get; } =
    [
        new("es", "Spanish", "Español", "dictionary-es@4.0.0", "spa_news_2023_1M"),
        new("fr", "French", "Français", "dictionary-fr@3.0.0", "fra_news_2024_1M"),
        new("de", "German", "Deutsch", "dictionary-de@3.0.0", "deu_news_2024_1M"),
        new("it", "Italian", "Italiano", "dictionary-it@2.0.0", "ita_news_2024_1M"),
        new("pt-BR", "Portuguese (Brazil)", "Português (Brasil)", "dictionary-pt@4.0.0", "por_news_2024_1M"),
        new("pt-PT", "Portuguese (Portugal)", "Português (Portugal)", "dictionary-pt-pt@2.0.0", "por_news_2024_1M"),
        new("nl", "Dutch", "Nederlands", "dictionary-nl@2.0.0", "nld_news_2024_1M"),
        new("ca", "Catalan", "Català", "dictionary-ca@3.0.0", "cat_news_2022_300K"),
        new("gl", "Galician", "Galego", "dictionary-gl@3.0.0", "glg_wikipedia_2021_300K"),
        new("eu", "Basque", "Euskara", "dictionary-eu@4.0.0", "eus_wikipedia_2021_300K"),
        new("pl", "Polish", "Polski", "dictionary-pl@2.0.0", "pol_news_2024_1M"),
        new("cs", "Czech", "Čeština", "dictionary-cs@4.0.0", "ces_news_2024_1M"),
        new("sk", "Slovak", "Slovenčina", "dictionary-sk@2.0.0", "slk_newscrawl_2016_1M"),
        new("sl", "Slovenian", "Slovenščina", "dictionary-sl@3.0.0", "slv_news_2020_1M"),
        new("hr", "Croatian", "Hrvatski", "dictionary-hr@2.0.0", "hrv_news_2020_1M"),
        new("sr", "Serbian", "Српски", "dictionary-sr@4.0.0", "srp_wikipedia_2021_1M"),
        new("ro", "Romanian", "Română", "dictionary-ro@3.0.0", "ron_news_2024_1M"),
        new("hu", "Hungarian", "Magyar", "dictionary-hu@3.0.0", "hun_news_2024_1M"),
        new("sv", "Swedish", "Svenska", "dictionary-sv@4.0.0", "swe_news_2023_1M"),
        new("da", "Danish", "Dansk", "dictionary-da@6.0.0", "dan_news_2022_300K"),
        new("nb", "Norwegian (Bokmål)", "Norsk bokmål", "dictionary-nb@3.0.0", "nob_newscrawl_2019_1M"),
        new("is", "Icelandic", "Íslenska", "dictionary-is@2.0.0", "isl_newscrawl_2019_300K"),
        new("et", "Estonian", "Eesti", "dictionary-et@2.0.0", "est_news_2022_300K"),
        new("lv", "Latvian", "Latviešu", "dictionary-lv@2.0.0", "lav_news_2020_300K"),
        new("lt", "Lithuanian", "Lietuvių", "dictionary-lt@2.0.0", "lit_news_2020_1M"),
        new("el", "Greek", "Ελληνικά", "dictionary-el@4.0.0", "ell_news_2024_1M"),
        new("ru", "Russian", "Русский", "dictionary-ru@3.0.0", "rus_news_2024_1M"),
        new("uk", "Ukrainian", "Українська", "dictionary-uk@4.0.0", "ukr_news_2024_1M"),
        new("bg", "Bulgarian", "Български", "dictionary-bg@2.0.0", "bul_news_2022_1M"),
        new("tr", "Turkish", "Türkçe", "dictionary-tr@2.0.0", "tur_news_2024_1M"),
        new("vi", "Vietnamese", "Tiếng Việt", "dictionary-vi@3.0.0", "vie_news_2022_1M"),
    ];

    public static LanguageInfo? Find(string code) => All.FirstOrDefault(l => string.Equals(l.Code, code, StringComparison.OrdinalIgnoreCase));

    /// <summary>The English name for a code the app sends to the model ("fr" → "French"); the code itself if unknown.</summary>
    public static string NameOf(string code) => Find(code)?.Name ?? code;
}
