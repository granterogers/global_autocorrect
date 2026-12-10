using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using GlobalAutocorrect.Core.Ai;
using GlobalAutocorrect.Core.Instant;
using GlobalAutocorrect.Core.Tests.Instant;
using GlobalAutocorrect.Core.Tests.Simulated;
using GlobalAutocorrect.Core.Text;
using Xunit;

namespace GlobalAutocorrect.Core.Tests.Language;

/// <summary>
/// D235, user: "ideally a person should be able to add whichever language they want". A small made-up French pack stands
/// in for a downloaded one (the real packs are built on GitHub from Hunspell dictionaries and Leipzig corpora). All text
/// here is made up (8.6).
/// </summary>
[Collection("Tunables")]
public sealed class LanguagePackTests
{
    // Most frequent first, as a pack's freq.txt is.
    private static readonly string[] FrenchWords =
    [
        "de", "la", "le", "et", "les", "des", "est", "en", "un", "une", "pour", "que", "qui", "dans", "pas", "je", "suis",
        "nous", "vous", "avec", "ce", "très", "bien", "merci", "beaucoup", "demain", "matin", "retard", "réunion", "bonjour",
        "travail", "maison", "voiture", "envoyer", "rapport", "ami", "avons", "sommes", "aujourd'hui", "désolé",
    ];

    /// <summary>A pack folder: pack.dic/.aff (a plain word list) and freq.txt.</summary>
    internal static string MakePackDir(string[] words)
    {
        string dir = Path.Combine(Path.GetTempPath(), "ga-pack-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "pack.aff"), "SET UTF-8\n", new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(dir, "pack.dic"), words.Length + "\n" + string.Join("\n", words) + "\n", new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(dir, "freq.txt"), string.Join("\n", words.Select((w, i) => $"{w} {100_000 - i * 1000}")) + "\n", new UTF8Encoding(false));
        return dir;
    }

    private static readonly Lazy<LanguagePack> FrenchLazy = new(() =>
        LanguagePack.Load(MakePackDir(FrenchWords), "fr", "French", HunspellTests.Shared, freq => new SymSpellSuggester(freq))!);

    internal static LanguagePack French => FrenchLazy.Value;

    private static string? Lang(string text) => LanguageGuess.Language(text, [French], HunspellTests.Shared);

    [Fact]
    public void R1_9_D235_APacksCommonWordsAreThoseEnglishNeverUses()
    {
        Assert.Contains("je", French.Common);
        Assert.Contains("suis", French.Common);
        Assert.DoesNotContain("est", French.Common);  // "est" is in the English dictionary (the brain's French list has it)
        Assert.DoesNotContain("la", French.Common);   // an English word too
        Assert.DoesNotContain("pas", French.Common);  // "pas" is in the English dictionary
    }

    [Theory]
    [InlineData("je suis en retard ce matin")]
    [InlineData("merci beaucoup, à demain")]
    [InlineData("Bonjour, nous avons une réunion demain")]
    public void R1_9_D235_TextInAnAddedLanguageIsThatLanguage(string text) => Assert.Equal("fr", Lang(text));

    [Theory]
    [InlineData("I am running late this morning")]
    [InlineData("see you tomorrow at the meeting")]
    [InlineData("the rapport with the team is great")]
    public void R1_9_D235_EnglishStaysEnglishWithAPack(string text) => Assert.Null(Lang(text));

    [Fact]
    public void R1_9_D235_ATieGoesToALanguageTheUserAdded()
    {
        // German's list has "morgen"; a Dutch pack knows "bedankt" (made-up pack, as the real one: "morgen" is English too).
        var dutch = LanguagePack.Load(MakePackDir(["het", "een", "bedankt", "morgen", "tot"]), "nl", "Dutch", HunspellTests.Shared, null)!;
        Assert.Equal("de", LanguageGuess.Language("bedankt, tot morgen", [], HunspellTests.Shared));
        Assert.Equal("nl", LanguageGuess.Language("bedankt, tot morgen", [dutch], HunspellTests.Shared));
    }

    [Fact]
    public void R1_9_D251_ATieBetweenAddedLanguagesGoesToTheOneThatKnowsTheWords()
    {
        // Languages eval (made-up text): French "Le restaurant" with Spanish and French added tied on "le" and went to
        // Spanish, listed first, so "restaurant" was fixed into Spanish ("restaurante") as it was typed.
        var french = LanguagePack.Load(MakePackDir([.. FrenchWords, "restaurant", "excellent"]), "fr", "French", HunspellTests.Shared, null)!;
        var spanish = LanguagePack.Spanish(SpanishAssets.Speller, null);
        Assert.Equal("fr", LanguageGuess.Language("Le restaurant", [spanish, french], HunspellTests.Shared));
        Assert.Equal("es", LanguageGuess.Language("Le restaurante", [spanish, french], HunspellTests.Shared));
        try
        {
            Core.Learning.Tunables.Apply(new Dictionary<string, double> { ["Lang.TieByDictionary"] = 0 });
            Assert.Equal("es", LanguageGuess.Language("Le restaurant", [spanish, french], HunspellTests.Shared));
        }
        finally { Core.Learning.Tunables.Apply(null); }
    }

    [Fact]
    public void R1_9_D235_AnotherScriptIsNeverEnglish()
    {
        Assert.Equal(LanguageGuess.Unknown, LanguageGuess.Language("Привет, как дела сегодня?", [], HunspellTests.Shared));
        Assert.Null(LanguageGuess.Language("Hi Олег, see you at the meeting tomorrow", [], HunspellTests.Shared));
    }

    [Fact]
    public void R1_9_D235_AnAddedLanguageIsSentAsItself()
    {
        var h = new Harness(model: s => s.Replace("rapprot", "rapport"), latencyMs: 50, languages: [French]);
        h.Type("Je vais envoyer le rapprot demain matin. ");
        h.Wait(3000);
        Assert.Equal("Je vais envoyer le rapport demain matin. ", h.Text);
        Assert.Equal("fr", Assert.Single(h.Llm!.Languages));
    }

    [Fact]
    public void R4_3_D235_TheAddedLanguagesInstantLayerPutsAccentsBack()
    {
        var c = new InstantCorrector(French.Speller, French.Suggester!, _ => false) { Language = "fr" };
        Assert.Equal("très", c.TryCorrect("tres", false, null, null));
        Assert.Null(c.TryCorrect("matin", false, null, null));
    }

    [Fact]
    public void R5_4_D235_TheModelIsToldTheLanguage()
    {
        var p = PromptTemplate.ForLanguage("French");
        Assert.Contains("written in French", p.System);
        Assert.Contains("Never translate", p.System);
        Assert.Same(p, PromptTemplate.ForLanguage("French"));   // one per language: its prompt cache is reused
        Assert.Equal("French", LanguageCatalogue.NameOf("fr"));
    }

    // ---- Install ------------------------------------------------------------------------------------------------------

    private static byte[] Zip(params (string Name, string Text)[] files)
    {
        var ms = new MemoryStream();
        using (var z = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, text) in files)
                using (var w = new StreamWriter(z.CreateEntry(name).Open())) w.Write(text);
        return ms.ToArray();
    }

    private static (LanguagePacks Packs, string Root) Store(byte[] zip, string? sha = null)
    {
        string root = Path.Combine(Path.GetTempPath(), "ga-packs-" + Guid.NewGuid().ToString("N"));
        string index = $$"""{ "packs": [ { "code": "fr", "file": "fr.zip", "bytes": {{zip.Length}}, "sha256": "{{sha ?? Convert.ToHexString(SHA256.HashData(zip))}}" } ] }""";
        return (new LanguagePacks(root, (url, _) => Task.FromResult(url.AbsolutePath.EndsWith("languages.json") ? Encoding.UTF8.GetBytes(index) : zip)), root);
    }

    [Fact]
    public async Task R11_4_D235_APackIsCheckedUnpackedAndLoaded()
    {
        var zip = Zip(("pack.dic", "2\nbonjour\nmerci\n"), ("pack.aff", "SET UTF-8\n"), ("freq.txt", "bonjour 10\nmerci 5\n"), ("LICENSE.txt", "MPL"), ("../evil.txt", "x"));
        var (packs, root) = Store(zip);
        Assert.False(packs.IsInstalled("fr"));
        await packs.InstallAsync("fr", CancellationToken.None);
        Assert.True(packs.IsInstalled("fr"));
        Assert.False(File.Exists(Path.Combine(root, "evil.txt")));
        var pack = packs.Load("fr", HunspellTests.Shared);
        Assert.NotNull(pack);
        Assert.True(pack!.Speller.IsValid("merci"));
        Assert.Equal("French", pack.Name);
    }

    [Fact]
    public async Task R11_4_D235_APackThatDoesNotMatchItsChecksumIsNotInstalled()
    {
        var zip = Zip(("pack.dic", "1\nbonjour\n"), ("pack.aff", "SET UTF-8\n"), ("freq.txt", "bonjour 10\n"));
        var (packs, root) = Store(zip, sha: new string('0', 64));
        await Assert.ThrowsAsync<InvalidDataException>(() => packs.InstallAsync("fr", CancellationToken.None));
        Assert.False(packs.IsInstalled("fr"));
        Assert.False(Directory.Exists(Path.Combine(root, "fr")));
    }

    [Fact]
    public async Task R11_4_D235_AnIncompletePackIsNotInstalled()
    {
        var (packs, _) = Store(Zip(("pack.dic", "1\nbonjour\n")));
        await Assert.ThrowsAsync<InvalidDataException>(() => packs.InstallAsync("fr", CancellationToken.None));
        Assert.False(packs.IsInstalled("fr"));
    }

    [Fact]
    public void R9_3_D235_EveryLanguageOnOfferHasACorpusAndADictionary()
    {
        Assert.True(LanguageCatalogue.All.Count >= 30);
        Assert.Equal(LanguageCatalogue.All.Count, LanguageCatalogue.All.Select(l => l.Code).Distinct().Count());
        Assert.All(LanguageCatalogue.All, l => Assert.Matches(@"^dictionary-[a-z-]+@\d+\.\d+\.\d+$", l.Npm));
        Assert.All(LanguageCatalogue.All, l => Assert.Matches(@"^[a-z]{3}(-[a-z]{2})?_[a-z]+_\d{4}_(1M|300K)$", l.Corpus));
    }
}
