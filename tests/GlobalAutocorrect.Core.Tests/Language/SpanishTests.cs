using GlobalAutocorrect.Core.Instant;
using GlobalAutocorrect.Core.Learning;
using GlobalAutocorrect.Core.Tests.Instant;
using GlobalAutocorrect.Core.Tests.Simulated;
using GlobalAutocorrect.Core.Text;
using Xunit;

namespace GlobalAutocorrect.Core.Tests.Language;

/// <summary>D220: the shipped Spanish dictionary (es_ES, rla-es) and frequencies (Leipzig spa_news_2023_1M), loaded once.</summary>
public static class SpanishAssets
{
    private static readonly Lazy<HunspellSpellChecker> SpellerLazy = new(() => HunspellSpellChecker.SpanishFromAssets(HunspellTests.Assets())!);
    private static readonly Lazy<SymSpellSuggester> SuggesterLazy = new(() => SymSpellSuggester.SpanishFromAssets(HunspellTests.Assets())!);
    private static readonly Lazy<SymSpellSuggester> EnglishLazy = new(() => SymSpellSuggester.FromAssets(HunspellTests.Assets()));
    public static HunspellSpellChecker Speller => SpellerLazy.Value;
    public static SymSpellSuggester Suggester => SuggesterLazy.Value;
    public static SymSpellSuggester English => EnglishLazy.Value;
}

/// <summary>
/// D220, user (2026-12-07): "It's still also tripping up a lot when im typing Spanish", "Should be smart enough to see
/// that", "and perhaps even include Spanish correction in that instance". All text here is made up (8.6).
/// </summary>
[Collection("Tunables")]
public sealed class SpanishTests
{
    private static string? Lang(string text) => LanguageGuess.Language(text, SpanishAssets.Speller, HunspellTests.Shared);

    [Theory]
    [InlineData("Claro, te llamo despues de comer")]   // no accents, few common words: the dictionary tells
    [InlineData("Perfecto, lo reviso esta tarde y te aviso")]
    [InlineData("Vale, lo miro")]
    public void R1_9_D220_SpanishWithoutAccentsIsSpanish(string text) => Assert.Equal("es", Lang(text));

    [Theory]
    [InlineData("Thanks for the update, I'll call you tomorrow.")]
    [InlineData("i went thier with teh dog yesterday")]
    [InlineData("New starter checklist: laptop, building pas, email account, adn a desk ear he window.")]
    [InlineData("Sounds good, see you at the cafe later")]
    [InlineData("We had a fiesta at the office and it was great.")]
    [InlineData("Can you send me the report before Friday? Thanks")]
    [InlineData("Thakms,")]
    public void R1_9_D220_EnglishStaysEnglishWithTheSpanishDictionary(string text) => Assert.Null(Lang(text));

    [Fact]
    public void R1_9_D220_OnlyTheLastRunOfSentencesInOneLanguageIsSent()
    {
        const string text = "Thanks for teh update. Nos vemos mañana en la oficina.";
        Assert.Equal(text.IndexOf("Nos", StringComparison.Ordinal), LanguageGuess.SameLanguageTail(text, SpanishAssets.Speller, HunspellTests.Shared));
        Assert.Equal(0, LanguageGuess.SameLanguageTail("Hola Ana. Gracias por todo.", SpanishAssets.Speller, HunspellTests.Shared));
        Assert.Equal(0, LanguageGuess.SameLanguageTail("I saw teh report. It looks good.", SpanishAssets.Speller, HunspellTests.Shared));
    }

    [Theory]
    [InlineData("tambien", "también")]
    [InlineData("despues", "después")]
    [InlineData("manana", "mañana")]
    [InlineData("reunion", "reunión")]
    [InlineData("porqeu", "porque")]
    [InlineData("gracais", "gracias")]
    [InlineData("necesito", null)]   // a Spanish word: left alone
    [InlineData("esta", null)]       // "esta" or "está": the AI decides in context
    public void R4_3_D220_TheSpanishInstantLayer(string typed, string? expected)
    {
        var c = new InstantCorrector(SpanishAssets.Speller, SpanishAssets.Suggester, _ => false) { Spanish = true };
        Assert.Equal(expected, c.TryCorrect(typed, isSentenceStart: false));
    }

    [Fact]
    public void R1_9_D220_SpanishIsCorrectedAsSpanish()
    {
        var h = new Harness(model: s => s.Replace("informe", "informe"), latencyMs: 50, suggester: SpanishAssets.English, spanish: true);
        h.Type("Necesito el informe tambien para el lunes. ");
        h.Wait(3000);
        Assert.Equal("Necesito el informe también para el lunes. ", h.Text);
        Assert.Equal("es", Assert.Single(h.Llm!.Languages));
    }

    [Fact]
    public void R1_9_D220_SpanishCorrectionCanBeSwitchedOff()
    {
        try
        {
            Tunables.Apply(new Dictionary<string, double> { ["Lang.CorrectSpanish"] = 0 });
            var h = new Harness(model: s => s.Replace("tambien", "también"), latencyMs: 50, suggester: SpanishAssets.English, spanish: true);
            h.Type("Necesito el informe tambien para el lunes. ");
            h.Wait(3000);
            Assert.Equal("Necesito el informe tambien para el lunes. ", h.Text);
            Assert.Empty(h.Llm!.Requests);
        }
        finally { Tunables.Apply(new Dictionary<string, double>()); }
    }

    [Fact]
    public void R1_9_D220_TheFirstWordsOfASpanishSentenceAreNotFixedAsEnglish()
    {
        // Before: "Bueno" became "Been" and "Perfecto" "Perfect", each the first word of its sentence, too few to tell.
        var h = new Harness(model: s => s, latencyMs: 50, suggester: SpanishAssets.English, spanish: true);
        h.Type("Hola Marta, gracias por el mensaje.\nBueno ");
        h.Wait(500);
        Assert.Equal("Hola Marta, gracias por el mensaje.\nBueno ", h.Text);
        h.Type("Perfecto ");
        h.Wait(500);
        Assert.EndsWith("Bueno Perfecto ", h.Text);
    }

    [Fact]
    public void R1_9_D220_ASpanishWordAtTheStartOfAnEnglishFieldIsLeftForTheAi()
    {
        var h = new Harness(model: s => s, latencyMs: 50, suggester: SpanishAssets.English, spanish: true);
        h.Type("ok bueno ");   // lower case: a capital at the field's start is left alone anyway (D141)
        h.Wait(500);
        Assert.Equal("ok bueno ", h.Text);
    }

    [Fact]
    public void R1_9_D220_AReplyUnderASpanishMessageIsSpanish()
    {
        var h = new Harness(model: s => s.Replace("Oye", "One"), latencyMs: 50, suggester: SpanishAssets.English, spanish: true);
        h.Ed.Text = "Hola, ¿puedes revisar el contrato hoy? Gracias.\n\n";
        h.Ed.Caret = h.Ed.Text.Length;
        h.Type("Oye, ok. ");
        h.Wait(3000);
        Assert.EndsWith("\n\nOye, ok. ", h.Text);
        Assert.All(h.Llm!.Languages, l => Assert.Equal("es", l));
    }

    [Fact]
    public void R1_9_D220_EnglishThenSpanishSendsEachInItsOwnLanguage()
    {
        // The model stand-in "corrects" Spanish towards English if it ever sees it as English.
        var h = new Harness(model: s => s.Replace("teh", "the").Replace("vemos", "seems"), latencyMs: 50, suggester: SpanishAssets.English, spanish: true);
        h.Type("Thanks for teh update. ");
        h.Wait(2000);
        h.Type("Nos vemos mañana en la oficina. ");
        h.Wait(2000);
        Assert.Equal("Thanks for the update. Nos vemos mañana en la oficina. ", h.Text);
        Assert.Equal("es", h.Llm!.Languages[^1]);
        Assert.DoesNotContain("Thanks", h.Llm.Requests[^1]);
    }

    [Fact]
    public void R1_9_D220_EnglishAfterSpanishIsEnglishAgain()
    {
        var h = new Harness(model: s => s.Replace("teh", "the"), latencyMs: 50, suggester: SpanishAssets.English, spanish: true);
        h.Type("Gracias por todo, nos vemos.\nI saw teh report and it is fine. ");
        h.Wait(3000);
        Assert.Equal("Gracias por todo, nos vemos.\nI saw the report and it is fine. ", h.Text);
    }

    public static TheoryData<string> TypistMessages() =>
        [.. File.ReadLines(EvalData.EvalDataFiles.Path_("spanish.jsonl")).Select(l => System.Text.Json.JsonDocument.Parse(l).RootElement.GetProperty("id").GetString()!)];

    /// <summary>
    /// D220: the Spanish and mixed messages the human typist types on GitHub (data/eval/spanish.jsonl, made up), through
    /// the engine with the shipped dictionaries and a stand-in model that fixes exactly the listed typos, as the E2E one
    /// does. Each comes out as written: Spanish fixed as Spanish, English as English, nothing translated.
    /// </summary>
    [Theory]
    [MemberData(nameof(TypistMessages))]
    public void R1_9_D220_TheTypistsSpanishMessagesComeOutRight(string id)
    {
        var row = File.ReadLines(EvalData.EvalDataFiles.Path_("spanish.jsonl")).Select(l => System.Text.Json.JsonDocument.Parse(l).RootElement)
            .Single(r => r.GetProperty("id").GetString() == id);
        string clean = row.GetProperty("clean").GetString()!, noisy = row.GetProperty("noisy").GetString()!;
        var fixes = noisy.Replace('\n', ' ').Split(' ').Zip(clean.Replace('\n', ' ').Split(' ')).Where(p => p.First != p.Second).ToDictionary(p => p.First, p => p.Second);
        string Oracle(string t) => string.Join("\n", t.Split('\n').Select(line => string.Join(' ', line.Split(' ').Select(w => fixes.GetValueOrDefault(w, w)))));
        var h = new Harness(model: Oracle, latencyMs: 80, suggester: SpanishAssets.English, spanish: true, options: new Core.Engine.EngineOptions());
        h.Type(noisy + " ");
        h.Wait(6000);
        Assert.Equal(clean, h.Text.TrimEnd());
    }

    [Fact]
    public void R1_9_D220_AnEnglishEmailAfterASpanishMessageInTheSameBoxIsEnglish()
    {
        // Stress run 102 (made-up text, from the generated set): "Oliiver," alone on the greeting line stayed as typed in
        // every editor: the box remembered Spanish, and neither the Spanish layer nor the Spanish rules knew "Oliver".
        var fixes = new Dictionary<string, string> { ["porqeu"] = "porque", ["Oliiver,"] = "Oliver,", ["ov"] = "of" };
        string Oracle(string t) => string.Join("\n", t.Split('\n').Select(line => string.Join(' ', line.Split(' ').Select(w => fixes.GetValueOrDefault(w, w)))));
        var h = new Harness(model: Oracle, latencyMs: 80, suggester: SpanishAssets.English, spanish: true, options: new Core.Engine.EngineOptions());
        h.Type("Hola Marta, te escribo porqeu no pude llamarte ayer.\n\nOliiver,\n\nWhich ov you left a sandwich in the fridge? ");
        h.Wait(6000);
        Assert.Equal("Hola Marta, te escribo porque no pude llamarte ayer.\n\nOliver,\n\nWhich of you left a sandwich in the fridge?", h.Text.TrimEnd());
    }

    [Fact]
    public void R1_9_D220_AnEnglishLineAfterAMixedOneIsNotFixedAsSpanish()
    {
        // Stress run 102 (misbehaving-model slot): "aor", meant "or", on an English line after one ending in Spanish became "por".
        var fixes = new Dictionary<string, string> { ["aor"] = "or", ["teh"] = "the" };
        string Oracle(string t) => string.Join("\n", t.Split('\n').Select(line => string.Join(' ', line.Split(' ').Select(w => fixes.GetValueOrDefault(w, w)))));
        var h = new Harness(model: Oracle, latencyMs: 80, suggester: SpanishAssets.English, spanish: true, options: new Core.Engine.EngineOptions());
        h.Type("Thanks for the update. Nos vemos mañana en la oficina.\nTea aor coffee before teh meeting? ");
        h.Wait(6000);
        Assert.Equal("Thanks for the update. Nos vemos mañana en la oficina.\nTea or coffee before the meeting?", h.Text.TrimEnd());
    }

    [Fact]
    public void R1_9_D220_TheBrainCanCarryASpanishPrompt()
    {
        string prompt = """{"system":"Corrige errores de escritura en español sin traducir nunca el texto.","examples":[{"role":"user","content":"hola"},{"role":"assistant","content":"Hola"}]}""";
        var b = Brain.Parse($$"""{"format":1,"updated":"2026-12-07T00:00:00Z","promptSpanish":{{prompt}}}""");
        Assert.NotNull(b?.PromptSpanish);
        Assert.StartsWith("Corrige", b!.PromptSpanish!.ToTemplate().System);
    }
}
