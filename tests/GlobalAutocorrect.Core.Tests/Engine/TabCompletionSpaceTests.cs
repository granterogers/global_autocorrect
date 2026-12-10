using GlobalAutocorrect.Core.Tests.Simulated;
using Xunit;

namespace GlobalAutocorrect.Core.Tests.Engine;

/// <summary>
/// D216 (user report, Intercom: "I click on tab to autocomplete... then I put a period, and there's a space before the
/// period"): Tab types the word and a space (D80); a mark typed straight after goes where that space is.
/// </summary>
[Collection("Tunables")]   // D245's switch test changes a brain value, as other Tunables tests do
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

    // ---- D245 (stress runs: "later .", "viernes .", "for hours ." after a completion, with Enter or a space at once) ----

    private static Harness Tidy(bool ai = false, bool spanish = false) =>
        new(ai ? s => s : null, options: new GlobalAutocorrect.Core.Engine.EngineOptions(), spanish: spanish);

    /// <summary>
    /// Enter typed within a few milliseconds of the mark: the input loop holds Enter while the last word's fix is waiting
    /// (D156), and asks for it before letting go. Enter is held from the completion on, before the mark is even read.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void R7_4_D245_EnterStraightAfterTheMarkIsHeldUntilTheSpaceIsGone(bool ai)
    {
        var h = Tidy(ai);
        h.Type("Thanks for the update, I wil");
        Assert.True(h.Engine.InsertAtCaret("l check it later "));
        Assert.True(h.Engine.WordAtEndWouldBeFixed());   // Enter, if it came now, would be held
        h.Clock.Advance(30);
        h.Engine.OnInput(h.Ed.TypeChar('.'));
        Assert.True(h.Engine.WordAtEndWouldBeFixed());
        h.Engine.FinishWordForEnter();                    // the held Enter
        for (int i = 0; i < 40 && h.Engine.InstantFixPendingAtEnd; i++) h.Wait(25);
        Assert.False(h.Engine.InstantFixPendingAtEnd);    // so Enter is let go
        h.Type("\nKind regards");
        h.Wait(3000);
        Assert.Equal("Thanks for the update, I will check it later.\nKind regards", h.Text);
    }

    [Fact]
    public void R7_4_D245_TheUsersOwnSpaceBeforeAHeldEnterGoesToo()
    {
        var h = Tidy();
        h.Type("I have been staring at it for hours .");
        Assert.True(h.Engine.WordAtEndWouldBeFixed());
        Assert.True(h.Engine.FinishWordForEnter());
        h.Wait(500);
        h.Type("\nThanks");
        Assert.Equal("I have been staring at it for hours.\nThanks", h.Text);
    }

    [Theory]
    [InlineData(80, false)]
    [InlineData(30, false)]
    [InlineData(80, true)]
    [InlineData(30, true)]
    public void R7_4_D245_AtASentenceEndTheSpaceGoesEvenAsTheAiStarts(int msPerKey, bool aiFixesItToo)
    {
        var h = new Harness(aiFixesItToo ? s => s.Replace("later .", "later.") : s => s, options: new GlobalAutocorrect.Core.Engine.EngineOptions());
        h.Type("Thanks, I will check it later . Then we can talk", msPerKey);
        h.Wait(3000);
        Assert.Equal("Thanks, I will check it later. Then we can talk", h.Text);
        Assert.Equal(0, h.Counters.DroppedWrites);   // and the AI, starting at the same space, loses nothing
    }

    [Theory]
    [InlineData("Hola equipo, el pedido llega el viernes . Gracias", "Hola equipo, el pedido llega el viernes. Gracias")]
    [InlineData("Hola equipo , el pedido llega el viernes", "Hola equipo, el pedido llega el viernes")]
    public void R7_4_D245_InSpanishTooForAFullStopOrComma(string typed, string meant)
    {
        var h = Tidy(spanish: true);
        h.Type(typed);
        h.Wait(3000);
        Assert.Equal(meant, h.Text);
    }

    [Fact]
    public void R7_4_D245_InSpanishOtherMarksAreLeft()
    {
        var h = Tidy(spanish: true);
        h.Type("Hola equipo, el pedido llega el viernes ? Gracias");
        h.Wait(3000);
        Assert.Equal("Hola equipo, el pedido llega el viernes ? Gracias", h.Text);
    }

    [Fact]
    public void R7_4_D245_TheSwitchTurnsItOff()
    {
        try
        {
            GlobalAutocorrect.Core.Learning.Tunables.Apply(new Dictionary<string, double> { ["Tidy.MarkSpaceAlways"] = 0 });
            var h = Tidy(ai: true);
            h.Type("Thanks, I will check it later . Then we can talk");
            h.Wait(3000);
            Assert.Equal("Thanks, I will check it later . Then we can talk", h.Text);
        }
        finally { GlobalAutocorrect.Core.Learning.Tunables.Apply(null); }
    }
}
