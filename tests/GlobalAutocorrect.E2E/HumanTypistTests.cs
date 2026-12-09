using Xunit;

namespace GlobalAutocorrect.E2E;

/// <summary>D219: the human typist's reading of what Tab typed (no screen: logic only).</summary>
public sealed class HumanTypistTests
{
    private const string Noisy = "Thanks, let me know if you hvae any questions.";
    private const string Clean = "Thanks, let me know if you have any questions.";

    [Fact]
    public void R7_4_D219_TabTextIsWhatTheFieldGained() =>
        Assert.Equal("if you have ", RealTypingTests.Inserted("let me know ", "let me know if you have "));

    [Fact]
    public void R7_4_D219_TabTextBeforeTheSignatureBelow() =>
        Assert.Equal("lth ", RealTypingTests.Inserted("hea\nBest, Sam", "health \nBest, Sam"));

    [Fact]
    public void R7_4_D219_AnotherChangeMakesItUnclear() =>
        Assert.Null(RealTypingTests.Inserted("I dont kn", "I don't know "));

    /// <summary>D243: a fix landed earlier on the line as Tab went in: the completion is still found at the caret.</summary>
    [Fact]
    public void R7_4_D243_TabTextIsFoundAtTheCaretWhenAFixLandedToo() =>
        Assert.Equal("turday film starts ", RealTypingTests.InsertedAtCaret("Morning,\nCinema oj Sa", "Morning,\nCinema on Saturday film starts ", "Sa"));

    [Fact]
    public void R7_4_D243_TabTextAtTheCaretAboveTheSignature() =>
        Assert.Equal("attached report ", RealTypingTests.InsertedAtCaret("Hi Zoe, would yuo mind checking the \n\nBest, Sam", "Hi Zoe, would you mind checking the attached report \n\nBest, Sam", ""));

    [Fact]
    public void R7_4_D243_ALineThatChangedShapeIsStillUnclear() =>
        Assert.Null(RealTypingTests.InsertedAtCaret("let me knowif yo", "let me know if your ", "yo"));

    [Fact]
    public void R7_4_D219_AWholePhraseIsKeptAndTypingGoesOnAfterIt()
    {
        int start = Noisy.IndexOf("if", StringComparison.Ordinal);
        int to = RealTypingTests.Fits(Noisy, Clean, start, 0, "if you have any", out bool mark);
        Assert.Equal(Noisy.IndexOf("questions", StringComparison.Ordinal), to);
        Assert.False(mark);
    }

    [Fact]
    public void R7_4_D219_AWordBeforeItsFullStopIsKeptAndTheMarkComesNext()
    {
        int start = Noisy.IndexOf("questions", StringComparison.Ordinal);
        int to = RealTypingTests.Fits(Noisy, Clean, start, 3, "stions", out bool mark);
        Assert.Equal(Noisy.Length - 1, to);
        Assert.True(mark);
    }

    [Fact]
    public void R7_4_D219_TheLastWordWholeEndsTheLine()
    {
        const string n = "See you soon", c = "See you soon";
        Assert.Equal(n.Length, RealTypingTests.Fits(n, c, 8, 2, "on", out _));   // "so" typed, Tab gives "on "
    }

    [Fact]
    public void R7_4_D219_SomethingElseIsTakenBack()
    {
        int start = Noisy.IndexOf("if", StringComparison.Ordinal);
        Assert.Equal(-1, RealTypingTests.Fits(Noisy, Clean, start, 0, "if you need anything", out _));
        Assert.Equal(-1, RealTypingTests.Fits(Noisy, Clean, start, 0, "if you have any questions or", out _));
    }
}
