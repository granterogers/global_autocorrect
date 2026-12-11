using GlobalAutocorrect.Core.Session;
using Xunit;

namespace GlobalAutocorrect.Core.Tests.Session;

[Collection("Tunables")]
public class ResyncTests
{
    private static TypingSession Typed(string s)
    {
        var session = new TypingSession();
        long seq = 0;
        foreach (char c in s) session.Apply(new KeyInput(KeyKind.Char, c, ++seq, seq * 50));
        return session;
    }

    [Fact]
    public void R4_6_c_D61_AReadBehindTheKeysIsNeverAdopted()
    {
        // Random-typing test: a resync from a read that hadn't drawn the last two keys left the record two short, and a
        // later fix landed two characters off.
        var s = Typed("I could ");
        Assert.False(s.Resync("I cou"));
        Assert.Equal("I could ", s.Typed);
    }

    [Theory]
    [InlineData("Best wishes,\n", "Hi Ola,\n\nBest wishes,")]   // Enter pressed; the browser doesn't show the new line yet
    [InlineData("\n", "a long reply above the caret")]          // a record that is only the Enter
    [InlineData("call me at 5", "call me at 5\n")]               // the browser reports a line break at the caret
    public void R4_6_c_D77_ALineBreakAtTheCaretReportedDifferentlyStillMatches(string typed, string field) =>
        Assert.True(Typed(typed).MatchesField(field));

    [Theory]
    [InlineData("Best wishes,\n", "Best wishez,")]               // what comes before the line break must still match
    [InlineData("call me at 5", "call me at 6\n")]
    public void R4_6_c_D77_TextBeforeTheLineBreakMustStillMatch(string typed, string field) =>
        Assert.False(Typed(typed).MatchesField(field));

    [Theory]
    [InlineData("Notepad made it I Could ")]       // the app's own autocorrect changed text before the last key
    [InlineData("I could ")]                  // a space typed last reads as a non-breaking space
    public void R4_6_c_D61_AFieldThatShowsTheLastKeyIsAdopted(string field)
    {
        var s = Typed("I could ");
        Assert.True(s.Resync(field));
    }

    [Fact]
    public void R4_6_c_D213_AFieldThatJoinsTypedLinesIsTrustedOnlyForTheLineBeingTyped()
    {
        // GitHub's app run: Firefox read "ok thanks" + Enter + "sounds good" back as one line, and a capital fix for "ok"
        // went in one arrow step short ("oO").
        var s = Typed("ok thanks\nsounds good");
        Assert.True(s.Resync("ok thankssounds good"));
        Assert.Equal("sounds good", s.Typed);
        Assert.False(Typed("ok thanks\nsoudns good").Resync("ok thankssounds good"));   // the line itself differs: not adopted
    }

    [Theory]
    [InlineData("Hi Ola,\n\nteh end", "Hi Ola,\nthe end", "the end")]   // a blank line read as one break: not hidden
    [InlineData("I could ", "Notepad made it I Could ", "Notepad made it I Could ")]
    public void R4_6_c_D213_BreaksThatShowAreReadAsBefore(string typed, string field, string expected)
    {
        var s = Typed(typed);
        Assert.True(s.Resync(field));
        Assert.Equal(expected, s.Typed);
    }

    [Fact]
    public void R4_6_c_D213_TheBrainCanSwitchItOff()
    {
        try
        {
            Core.Learning.Tunables.Apply(new Dictionary<string, double> { ["Session.HiddenBreaks"] = 0 });
            var s = Typed("ok thanks\nsounds good");
            Assert.True(s.Resync("ok thankssounds good"));
            Assert.Equal("ok thankssounds good", s.Typed);
        }
        finally { Core.Learning.Tunables.Apply(null); }
    }

    [Fact]
    public void R4_6_c_D257_StartingAgainKeepsTheLinesTheRecordHad()
    {
        // User: "if I type quickly and just make new lines ... previous lines get forgotten about". The field's own change
        // (a capital) made the record start again, and only the last line was kept. Made-up text.
        var s = Typed("thanks for that\nsee yuo then\nbest ");
        Assert.True(s.Resync("thanks for that\nSee yuo then\nbest "));
        Assert.Equal("thanks for that\nSee yuo then\nbest ", s.Typed);
    }

    [Fact]
    public void R4_6_c_D257_LinesAboveThatWereNotTypedStayOut()
    {
        var s = Typed("see yuo\nbest ");
        Assert.True(s.Resync("A quoted line\nan older one\nSee yuo\nbest "));
        Assert.Equal("See yuo\nbest ", s.Typed);
    }

    [Fact]
    public void R4_6_c_D257_TheBrainCanSwitchItOff()
    {
        try
        {
            Core.Learning.Tunables.Apply(new Dictionary<string, double> { ["Session.ResyncKeepsLines"] = 0 });
            var s = Typed("thanks for that\nsee yuo then\nbest ");
            Assert.True(s.Resync("thanks for that\nSee yuo then\nbest "));
            Assert.Equal("best ", s.Typed);
        }
        finally { Core.Learning.Tunables.Apply(null); }
    }
}
