using GlobalAutocorrect.Core.Tests.Simulated;
using GlobalAutocorrect.Core.Text;
using Xunit;

namespace GlobalAutocorrect.Core.Tests.Text;

/// <summary>D116, user request: "just ignore any languages that aren't English" (1.9: UK English only).</summary>
[Collection("Tunables")]   // D213: one test changes the brain's word lists
public sealed class LanguageGuessTests
{
    [Theory]
    [InlineData("Hola Jose, ¿cómo estás?")]
    [InlineData("Hola Jose,")]
    [InlineData("Necesito que me llames mañana por la tarde para hablar del proyecto.")]
    [InlineData("Muchas gracias por tu ayuda, nos vemos el lunes")]
    [InlineData("Bonjour, merci pour votre message, je suis dans le bureau demain.")]
    [InlineData("Danke für die Nachricht, ich bin heute nicht im Büro.")]
    [InlineData("Obrigado pela ajuda, não posso hoje.")]
    [InlineData("Kannst du mir bitte die Datei schicken?")]   // D213: the torture set's sentences, read as English before
    [InlineData("Ci vediamo domani in ufficio.")]
    [InlineData("Buongiorno a tutti, come state?")]
    [InlineData("Non posso venire alla riunione oggi.")]
    public void R1_9_D116_OtherLanguagesAreRecognised(string text) => Assert.True(LanguageGuess.IsForeign(text), text);

    [Theory]
    [InlineData("Thanks for the update, I'll call you tomorrow.")]
    [InlineData("We had a fiesta at the office and it was great.")]
    [InlineData("The café on the corner does a good résumé workshop.")]
    [InlineData("i went thier with teh dog yesterday")]
    [InlineData("New starter checklist: laptop, building pas, email account, adn a desk ear he window.")]   // D145: typos, not French
    [InlineData("Thakms,")]
    [InlineData("Hi Jose,")]
    [InlineData("Can you send me the report before Friday? Thanks")]
    public void R1_9_D116_EnglishStaysEnglishTyposAndForeignWordsIncluded(string text) => Assert.False(LanguageGuess.IsForeign(text), text);

    [Fact]
    public void R1_9_D116_SpanishIsLeftAsTypedWhileEnglishIsStillCorrected()
    {
        // The model would "correct" Spanish words into English ones and fix the English typo.
        var h = new Harness(model: s => s.Replace("que", "queue").Replace("teh", "the").Replace("mañana", "manna"), latencyMs: 50);
        h.Type("Necesito que me llames mañana por la tarde.\nI saw teh report. ");
        h.Wait(3000);
        Assert.Equal("Necesito que me llames mañana por la tarde.\nI saw the report. ", h.Text);
    }

    [Fact]
    public void R1_9_D213_ASentenceInAnotherLanguageOnAnEnglishLineIsLeftAlone()
    {
        // Found by the fuzzer's mixed lines: the line read as English, so the instant layer made German "im" "I'm".
        var h = new Harness(model: s => s.Replace("teh", "the"), latencyMs: 50);
        h.Type("Thanks for your help with teh report last week. Ich bin heute im Büro. ");
        h.Wait(3000);
        Assert.Equal("Thanks for your help with the report last week. Ich bin heute im Büro. ", h.Text);
    }

    [Theory]
    [InlineData("Lang.Italian", "insieme amici belli")]
    [InlineData("Lang.German", "servus leute zusammen")]
    public void R1_9_D213_TheBrainCanTeachItMoreWords(string list, string text)
    {
        Assert.False(LanguageGuess.IsForeign(text));
        try
        {
            Core.Learning.WordLists.Apply(new Dictionary<string, Core.Learning.BrainWords> { [list] = new() { Add = [.. text.Split(' ')] } });
            Assert.True(LanguageGuess.IsForeign(text));
        }
        finally { Core.Learning.WordLists.Apply(null); }
    }
}
