using GlobalAutocorrect.Core.Learning;
using GlobalAutocorrect.Core.Tests.Simulated;
using Xunit;

namespace GlobalAutocorrect.Core.Tests.Engine;

/// <summary>
/// D207 (stress fuzzer, D203: about a quarter of fixes lost when the user clicks back or presses an edit key before
/// pausing): a fix still waiting when the typing session ends, and the answer of a request made as it ends, are kept with
/// the text around them and written at the next pause if the field still shows that text, through the usual checks.
/// </summary>
[Collection("Tunables")]
public sealed class KeptAcrossBreakTests
{
    private static Harness Make() => new(model: t => t.Replace("fiished", "finished").Replace("lokk", "look"), latencyMs: 400);

    private static void TypeThenStepAwayAndBack(Harness h, string text)
    {
        h.Type(text, 60);
        h.Engine.OnInput(h.Ed.MoveCaret(-4));   // an arrow key straight away: a session break, no pause
        h.Engine.Tick();
        h.Engine.OnInput(h.Ed.MoveCaret(4));    // back to the end
        h.Engine.Tick();
        h.Wait(8000);                           // then a real pause
    }

    [Fact]
    public void R4_6_D207_AFixWaitingWhenTheUserStepsAwayStillLands()
    {
        var h = Make();
        TypeThenStepAwayAndBack(h, "we have fiished the report and will send it");
        Assert.Equal("we have finished the report and will send it", h.Text);
    }

    [Fact]
    public void R4_6_D207_OnAnEarlierLineInABrowserItLandsToo()
    {
        var h = Make();
        h.Ed.CanPlaceCaret = true;   // placed through UI Automation (D122): no arrow keys counted across the line break
        h.Type("we have fiished the report\n", 60);
        TypeThenStepAwayAndBack(h, "and it looks good");
        Assert.Equal("we have finished the report\nand it looks good", h.Text);
    }

    [Fact]
    public void R4_6_D207_TextChangedSinceIsLeftAlone()
    {
        var h = Make();
        h.Type("we have fiished the report and will send it", 60);
        h.Engine.OnInput(h.Ed.MoveCaret(-4));
        h.Engine.Tick();
        // The user retypes the word themselves meanwhile: the kept fix no longer matches anything, so nothing is typed.
        h.Ed.Text = h.Ed.Text.Replace("fiished", "done"); h.Ed.Caret = h.Ed.Text.Length;
        h.Engine.OnInput(h.Ed.MoveCaret(0));
        h.Wait(8000);
        Assert.Equal("we have done the report and will send it", h.Text);
    }

    [Fact]
    public void R4_6_D207_TheBrainCanSwitchItOff()
    {
        try
        {
            Tunables.Apply(new Dictionary<string, double> { ["Write.KeepAcrossBreaks"] = 0 });
            var h = Make();
            TypeThenStepAwayAndBack(h, "we have fiished the report and will send it");
            Assert.Contains("fiished", h.Text);   // lost at the break, as before
        }
        finally { Tunables.Apply(null); }
    }

    [Fact]
    public void R10_2_D229_AKeptFixNotFoundIsNotLookedForOnEveryTick()
    {
        var h = Make();
        h.Type("we have fiished the report and will send it", 60);
        h.Engine.OnInput(h.Ed.MoveCaret(-4));
        h.Engine.Tick();
        h.Ed.Text = h.Ed.Text.Replace("fiished", "done"); h.Ed.Caret = h.Ed.Text.Length;   // the kept fix can't be found
        h.Engine.OnInput(h.Ed.MoveCaret(0));
        h.Wait(3000);   // let the answer come back and the pause begin
        int before = h.Ed.Reads;
        h.Wait(10_000);   // ten idle seconds: 400 ticks
        Assert.True(h.Ed.Reads - before <= 15, $"{h.Ed.Reads - before} field reads in 10 s at rest");
        Assert.Equal("we have done the report and will send it", h.Text);
    }
}
