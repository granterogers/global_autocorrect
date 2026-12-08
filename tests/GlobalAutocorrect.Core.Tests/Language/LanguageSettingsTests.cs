using GlobalAutocorrect.Core.Engine;
using GlobalAutocorrect.Core.Learning;
using GlobalAutocorrect.Core.Settings;
using GlobalAutocorrect.Core.Tests.Instant;
using GlobalAutocorrect.Core.Tests.Simulated;
using GlobalAutocorrect.Core.Text;
using Xunit;

namespace GlobalAutocorrect.Core.Tests.Language;

/// <summary>
/// D234, user: "if we want to add a language, that we do through settings. So obviously the default is only English", and
/// "often I'm in WhatsApp typing Spanish and it's not detected". All text here is made up (8.6).
/// </summary>
[Collection("Tunables")]
public sealed class LanguageSettingsTests
{
    private static string? Lang(string text) => LanguageGuess.Language(text, SpanishAssets.Speller, HunspellTests.Shared);

    [Fact]
    public void R9_3_D234_EnglishOnlyByDefaultAndSpanishOnceAdded()
    {
        var s = new AppSettings();
        Assert.Equal(["en"], s.Languages);
        Assert.False(s.ToEngineOptions(new EngineOptions()).CorrectSpanish);
        Assert.True((s with { Languages = ["en", "es"] }).ToEngineOptions(new EngineOptions()).CorrectSpanish);
        Assert.True(s.Corrects("en"));
    }

    [Fact]
    public void R9_3_D234_SettingsWithoutLanguagesStillLoadAsEnglishOnly()
    {
        string path = Path.Combine(Path.GetTempPath(), $"ga-settings-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, "{ \"PauseMs\": 900 }");
            var s = new SettingsStore(path).Load();
            Assert.Equal(900, s.PauseMs);
            Assert.False(s.Corrects("es"));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void R1_9_D234_SpanishIsLeftAsTypedUntilItIsAdded()
    {
        var off = new AppSettings().ToEngineOptions(new EngineOptions { TidySpacing = false });
        var h = new Harness(model: s => s.Replace("tambien", "también").Replace("teh", "the"), latencyMs: 50, suggester: SpanishAssets.English, spanish: true, options: off);
        h.Type("Necesito el informe tambien para el lunes. ");
        h.Wait(3000);
        Assert.Equal("Necesito el informe tambien para el lunes. ", h.Text);
        Assert.DoesNotContain("es", h.Llm!.Languages);
        h.Type("\nI saw teh report. ");
        h.Wait(3000);
        Assert.EndsWith("\nI saw the report. ", h.Text);   // English is corrected as always
    }

    [Theory]
    [InlineData("jaja si")]
    [InlineData("q tal")]
    [InlineData("dale perfecto")]
    [InlineData("si claro")]
    [InlineData("vale guay")]
    [InlineData("a que hora sales")]
    [InlineData("Jaja")]
    [InlineData("ok te veo alla")]
    public void R1_9_D234_ShortChatMessagesAreSpanish(string text) => Assert.Equal("es", Lang(text));

    [Theory]
    [InlineData("ok see you there")]
    [InlineData("lol yes")]
    [InlineData("on my way")]
    [InlineData("what time do you leave")]
    [InlineData("pasta for dinner")]
    [InlineData("Hola Jose, the report is ready")]
    [InlineData("I will call you later, it is fine")]
    [InlineData("the meeting is at 3, see you there")]
    public void R1_9_D234_EnglishChatStaysEnglish(string text) => Assert.Null(Lang(text));

    /// <summary>A chat app's box after a message is sent: empty, and a new field.</summary>
    private static void Send(Harness h, string newId)
    {
        h.Ed.Text = "";
        h.Ed.Caret = 0;
        h.Ed.Id = newId;
        h.Engine.SetTarget(h.Ed);
        h.Wait(200);
    }

    [Fact]
    public void R1_9_D234_ANewMessageInTheSameProgramStartsInItsLanguage()
    {
        var h = new Harness(model: s => s, latencyMs: 50, suggester: SpanishAssets.English, spanish: true);
        h.Ed.AppName = "WhatsApp";
        h.Type("Hola, nos vemos mañana en la oficina. ");
        h.Wait(2000);
        Send(h, "box-2");
        h.Type("Okis, porfi. ");   // nothing in it says Spanish
        h.Wait(2000);
        Assert.Equal("es", h.Llm!.Languages[^1]);
    }

    [Fact]
    public void R1_9_D234_WithoutTheProgramsMemoryTheNewMessageWasEnglish()
    {
        try
        {
            Tunables.Apply(new Dictionary<string, double> { ["Lang.AppRememberMinutes"] = 0 });
            var h = new Harness(model: s => s, latencyMs: 50, suggester: SpanishAssets.English, spanish: true);
            h.Ed.AppName = "WhatsApp";
            h.Type("Hola, nos vemos mañana en la oficina. ");
            h.Wait(2000);
            Send(h, "box-2");
            h.Type("Okis, porfi. ");
            h.Wait(2000);
            Assert.Equal("en", h.Llm!.Languages[^1]);
        }
        finally { Tunables.Apply(new Dictionary<string, double>()); }
    }

    [Fact]
    public void R1_9_D234_AnEnglishMessageInTheProgramEndsItsSpanish()
    {
        var h = new Harness(model: s => s, latencyMs: 50, suggester: SpanishAssets.English, spanish: true);
        h.Ed.AppName = "WhatsApp";
        h.Type("Hola, nos vemos mañana en la oficina. ");
        h.Wait(2000);
        Send(h, "box-2");
        h.Type("Thanks, I will see you there with the report. ");
        h.Wait(2000);
        Send(h, "box-3");
        h.Type("Okis, porfi. ");
        h.Wait(2000);
        Assert.Equal("en", h.Llm!.Languages[^1]);
    }

    [Fact]
    public void R1_9_D234_AnotherProgramDoesNotInheritTheLanguage()
    {
        var h = new Harness(model: s => s, latencyMs: 50, suggester: SpanishAssets.English, spanish: true);
        h.Ed.AppName = "WhatsApp";
        h.Type("Hola, nos vemos mañana en la oficina. ");
        h.Wait(2000);
        h.Ed.AppName = "OUTLOOK";
        Send(h, "mail-1");
        h.Type("Okis, porfi. ");
        h.Wait(2000);
        Assert.Equal("en", h.Llm!.Languages[^1]);
    }
}
