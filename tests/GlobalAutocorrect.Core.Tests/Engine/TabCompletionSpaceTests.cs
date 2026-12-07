using GlobalAutocorrect.Core.Tests.Simulated;
using Xunit;

namespace GlobalAutocorrect.Core.Tests.Engine;

/// <summary>
/// D216 (user report, Intercom: "I click on tab to autocomplete... then I put a period, and there's a space before the
/// period"): Tab types the word and a space (D80); a mark typed straight after goes where that space is.
/// </summary>
public sealed class TabCompletionSpaceTests
{
    [Theory]
    [InlineData('.')]
    [InlineData(',')]
    [InlineData('?')]
    public void R7_4_D216_AMarkStraightAfterACompletionTakesItsSpace(char mark)
    {
        var h = new Harness();
        h.Type("let me know if you have any ");
        Assert.True(h.Engine.InsertAtCaret("questions "));
        h.Type(mark.ToString());
        Assert.Equal($"let me know if you have any questions{mark}", h.Text);
    }

    /// <summary>D219 (the human typist, sandbox: "it's been a while !"): Shift goes down before "!", "?" and ":".</summary>
    [Theory]
    [InlineData('!')]
    [InlineData('?')]
    [InlineData(':')]
    public void R7_4_D219_AShiftedMarkTakesTheSpaceToo(char mark)
    {
        var h = new Harness();
        h.Type("it's been a ");
        Assert.True(h.Engine.InsertAtCaret("while "));
        h.Engine.OnInput(h.Ed.Modifier());   // Shift down
        h.Type(mark.ToString());
        Assert.Equal($"it's been a while{mark}", h.Text);
    }

    [Fact]
    public void R7_4_D216_EnterStraightAfterTheFullStopKeepsTheFix()
    {
        var h = new Harness();
        h.Type("let me know if you have any ");
        h.Engine.InsertAtCaret("questions ");
        h.Type(".\nKind regards");
        Assert.Equal("let me know if you have any questions.\nKind regards", h.Text);
    }

    [Fact]
    public void R7_4_D216_AnotherKeyFirstAndTheSpaceIsTheUsers()
    {
        var h = new Harness();
        h.Type("let me know if you have any ");
        h.Engine.InsertAtCaret("questions ");
        h.Type(" .");   // a second space: the user's own spacing, left as typed
        Assert.Equal("let me know if you have any questions  .", h.Text);
    }

    [Fact]
    public void R7_4_D216_OnlyTheCompletionsOwnSpace()
    {
        var h = new Harness();
        h.Type("let me know if you have any ");
        h.Engine.InsertAtCaret("questions");   // a completion without a space after it
        h.Type(" .");
        Assert.Equal("let me know if you have any questions .", h.Text);
    }

    [Fact]
    public void R7_4_D216_TheSwitchTurnsItOff()
    {
        try
        {
            GlobalAutocorrect.Core.Learning.Tunables.Apply(new Dictionary<string, double> { ["Suggest.MarkTakesSpace"] = 0 });
            var h = new Harness();
            h.Type("let me know if you have any ");
            h.Engine.InsertAtCaret("questions ");
            h.Type(".");
            Assert.Equal("let me know if you have any questions .", h.Text);
        }
        finally { GlobalAutocorrect.Core.Learning.Tunables.Apply(null); }
    }
}
