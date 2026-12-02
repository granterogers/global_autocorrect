using GlobalAutocorrect.Core.Learning;
using GlobalAutocorrect.Core.Tests.Simulated;
using Xunit;

namespace GlobalAutocorrect.Core.Tests.Engine;

/// <summary>
/// D212 (user report, Claude app: a character at the caret deleted by the AI eight times in 90 seconds, each time typed
/// back; "if I correct it more than once, that means I don't want you to recorrect it"). The same fix again in the same
/// place, soon after it was made, is a fix the user took back: not made again, word finished or not.
/// </summary>
[Collection("Tunables")]
public sealed class RepeatAfterUndoTests
{
    [Fact]
    public void R4_8_D212_AFixTakenBackAtTheCaretIsNotMadeAgain()
    {
        var h = new Harness(model: t => t.Replace("Wednesdays", "Wednesday"), latencyMs: 300);
        h.Engine.Mistakes = new GlobalAutocorrect.Core.Health.MistakeMemory();   // as the app has (D84)
        h.Type("we meet on Wednesdays", 60);
        h.Wait(3000);
        Assert.Equal("we meet on Wednesday", h.Text);   // the fix, once
        h.Type("s", 60);                                 // typed back, the word not finished
        h.Wait(4000);
        Assert.Equal("we meet on Wednesdays", h.Text);   // left as the user wants it
        h.Type(" at ten", 60);
        h.Wait(4000);
        Assert.Equal("we meet on Wednesdays at ten", h.Text);
    }

    [Theory]
    [InlineData("I saw teh dog. |Then I saw teh cat. ")]
    [InlineData("we meet on Wednesdays|, and on Wednesdays we eat")]
    [InlineData("I think teh plan is good|. I think teh team agrees")]
    public void R4_8_D212_TheSameTypoElsewhereIsTreatedAsBefore(string parts)
    {
        // The rule only stops a fix made again in the very same place: typing the same typo again elsewhere gives
        // exactly what it gave without the rule.
        string Run(bool on)
        {
            try
            {
                Tunables.Apply(new Dictionary<string, double> { ["Learn.RepeatIsUndo"] = on ? 1 : 0 });
                var h = new Harness(model: t => t.Replace("teh", "the").Replace("Wednesdays", "Wednesday"), latencyMs: 300);
                h.Engine.Mistakes = new GlobalAutocorrect.Core.Health.MistakeMemory();
                foreach (var part in parts.Split('|')) { h.Type(part, 60); h.Wait(3000); }
                return h.Text;
            }
            finally { Tunables.Apply(null); }
        }
        Assert.Equal(Run(on: false), Run(on: true));
    }

    [Fact]
    public void R4_8_D212_TheBrainCanSwitchItOff()
    {
        try
        {
            Tunables.Apply(new Dictionary<string, double> { ["Learn.RepeatIsUndo"] = 0 });
            var h = new Harness(model: t => t.Replace("Wednesdays", "Wednesday"), latencyMs: 300);
            h.Type("we meet on Wednesdays", 60);
            h.Wait(3000);
            h.Type("s", 60);
            h.Wait(4000);
            Assert.Equal("we meet on Wednesday", h.Text);   // made again, as before
        }
        finally { Tunables.Apply(null); }
    }
}
