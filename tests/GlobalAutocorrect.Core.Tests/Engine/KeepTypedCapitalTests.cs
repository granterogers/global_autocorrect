using GlobalAutocorrect.Core.Learning;
using GlobalAutocorrect.Core.Tests.Simulated;
using Xunit;

namespace GlobalAutocorrect.Core.Tests.Engine;

/// <summary>
/// D193 (user report, Intercom: "Best Wihes," never fixed; once D192 let the fix through, the model's "Best wishes,"
/// dropped the user's capital). A spelling fix keeps the capital the user typed; a capital is their style (4.5).
/// </summary>
[Collection("Tunables")]
public sealed class KeepTypedCapitalTests
{
    // The model writes the sign-off its own way, in lower case, as the real one does.
    private static Harness WithModel() => new(model: t => t.Replace("Wihes", "wishes").Replace("wirth", "worth"), latencyMs: 200);

    [Fact]
    public void R4_5_D193_AnAiSpellingFixKeepsTheCapitalTheUserTyped()
    {
        var h = WithModel();
        h.Type("Thanks for your help.\n\nBest Wihes,");
        h.Wait(4000);
        Assert.EndsWith("Best Wishes,", h.Text);
    }

    [Fact]
    public void R4_5_D193_ALowerCaseWordStaysLowerCase()
    {
        var h = WithModel();
        h.Type("It was wirth the wait.");
        h.Wait(4000);
        Assert.EndsWith("It was worth the wait.", h.Text);
    }

    [Fact]
    public void R4_5_D193_TheBrainCanSwitchItOff()
    {
        try
        {
            Tunables.Apply(new Dictionary<string, double> { ["Ai.KeepTypedCapital"] = 0 });
            var h = WithModel();
            h.Type("Thanks for your help.\n\nBest Wihes,");
            h.Wait(4000);
            Assert.EndsWith("Best wishes,", h.Text);   // the model's own way, as before
        }
        finally { Tunables.Apply(null); }
    }
}
