using GlobalAutocorrect.Core.Feedback;
using GlobalAutocorrect.Core.Tests.Instant;
using GlobalAutocorrect.Core.Tests.Simulated;
using Xunit;

namespace GlobalAutocorrect.Core.Tests.Feedback;

/// <summary>
/// D236, user: "if it's like they're training it to do a particular thing, then it should stay on their own local PC".
/// All text here is made up (8.6).
/// </summary>
[Collection("Tunables")]
public sealed class PersonalRulesTests
{
    private static bool IsWord(string w) => HunspellTests.Shared.IsValid(w);

    [Fact]
    public void R8_5_D236_ATypoLeftAsTypedBecomesAFix()
    {
        var r = Assert.Single(PersonalRules.Suggest("I'll see you at teh pub", "I'll see you at the pub", IsWord));
        Assert.Equal(new PersonalRule(PersonalRule.Fix, "teh", "the"), r);
        Assert.Equal("Always change “teh” to “the”", r.Describe);
    }

    [Fact]
    public void R8_5_D236_AWordOfTheUsersThatWasChangedBecomesAKeep()
    {
        Assert.Equal(new PersonalRule(PersonalRule.Keep, "Brexitland"), Assert.Single(PersonalRules.Suggest("Welcome to Brexit land", "Welcome to Brexitland", IsWord)));
        Assert.Equal(new PersonalRule(PersonalRule.Keep, "gonna"), Assert.Single(PersonalRules.Suggest("I'm going to call", "I'm gonna call", IsWord)));
    }

    [Fact]
    public void R8_5_D236_CapitalsAndPhrasesAreFixes()
    {
        Assert.Equal(new PersonalRule(PersonalRule.Fix, "iphone", "iPhone"), Assert.Single(PersonalRules.Suggest("my iphone died", "my iPhone died", IsWord)));
        Assert.Equal(new PersonalRule(PersonalRule.Fix, "alot", "a lot"), Assert.Single(PersonalRules.Suggest("thanks alot", "thanks a lot", IsWord)));
    }

    [Fact]
    public void R8_5_D236_TwoRealWordsTeachNothing()
    {
        // "form" for "from" depends on the sentence: a bug for the AI, not a rule.
        Assert.Empty(PersonalRules.Suggest("a letter form the bank", "a letter from the bank", IsWord));
        Assert.Empty(PersonalRules.Suggest("all good", "all good", IsWord));
    }

    [Fact]
    public void R8_5_D236_RulesAreKeptOnThisPcAndRemovable()
    {
        string path = Path.Combine(Path.GetTempPath(), $"ga-rules-{Guid.NewGuid():N}.json");
        try
        {
            var rules = new PersonalRules(path);
            rules.Add([new(PersonalRule.Fix, "Hose", "Jose"), new(PersonalRule.Keep, "gonna")]);
            var again = new PersonalRules(path);
            Assert.True(again.TryFix("hose", out var m));
            Assert.Equal("Jose", m);
            Assert.True(again.Keeps("Gonna"));
            again.Remove(again.Items.First(r => r.Kind == PersonalRule.Keep));
            Assert.False(new PersonalRules(path).Keeps("gonna"));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void R8_5_D236_TheEngineUsesThemAtOnce()
    {
        var before = PersonalRules.Active;
        try
        {
            var rules = new PersonalRules(null);
            rules.Add([new(PersonalRule.Fix, "hose", "Jose")]);
            PersonalRules.Active = rules;
            var h = new Harness();
            h.Type("I met hose today ");
            Assert.Equal("I met Jose today ", h.Text);   // a real word, changed because the user taught it
        }
        finally { PersonalRules.Active = before; }
    }
}
