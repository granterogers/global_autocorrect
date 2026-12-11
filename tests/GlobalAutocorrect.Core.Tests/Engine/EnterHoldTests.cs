using GlobalAutocorrect.Core.Health;
using GlobalAutocorrect.Core.Tests.Simulated;
using Xunit;

namespace GlobalAutocorrect.Core.Tests.Engine;

/// <summary>D154 (chat: the AI's fixes arrived after Enter had sent the message): Enter waits, briefly, for the line's fixes.</summary>
[Collection("Tunables")]
public sealed class EnterHoldTests
{
    private static void Send(Harness h)
    {
        h.Engine.OnInput(h.Ed.TypeChar('\n'));
        h.Ed.Text = "";   // the chat box sends the message and empties
        h.Ed.Caret = 0;
        h.Wait(500);
    }

    [Fact]
    public void R4_6_D154_AFieldThatEmptiesAfterEnterTwiceSendsOnEnter()
    {
        var h = new Harness();
        h.Ed.AppName = "chat";
        h.Engine.Health = new AppHealth();
        h.Type("See you at five");
        Send(h);
        Assert.False(h.Engine.Health.EnterSends("chat"));   // once could be anything
        h.Type("Bring the notes");
        Send(h);
        Assert.True(h.Engine.Health.EnterSends("chat"));
    }

    [Fact]
    public void R4_6_D161_ASendIsSeenWhenTypingHasResumedAndTheRecordStartsAgain()
    {
        // Teams: the box emptied on Enter, the user went straight on with the next message, and the record kept the old
        // one: 201 mismatches in 3 days, up to 57 a minute.
        var h = new Harness();
        h.Ed.AppName = "teams";
        h.Engine.Health = new AppHealth();
        for (int round = 0; round < 2; round++)
        {
            h.Type("See you at five");
            h.Engine.OnInput(h.Ed.TypeChar('\n'));
            h.Ed.Text = ""; h.Ed.Caret = 0;   // sent
            h.Type("Hi");                     // already typing the next one
            h.Wait(400);
            Assert.Equal("Hi", h.Engine.Session.Typed);   // the record is the box again, not "See you at five\nHi"
            h.Ed.Text = ""; h.Ed.Caret = 0;
            h.Engine.Session.Resync("");
        }
        Assert.True(h.Engine.Health.EnterSends("teams"));
    }

    [Fact]
    public void R4_6_D154_AnOrdinaryLineBreakIsNotASend()
    {
        var h = new Harness();
        h.Ed.AppName = "notes";
        h.Engine.Health = new AppHealth();
        h.Type("First line\nSecond line\nThird line\n");
        h.Wait(500);
        Assert.False(h.Engine.Health.EnterSends("notes"));
    }

    [Fact]
    public void R4_6_D156_AnInstantFixWaitingToBeWrittenIsReported()
    {
        // Stress, TinyMCE: "provkded." and Enter straight after; the fix was placed across the new paragraph and the break lost.
        var h = new Harness();
        h.Ed.BlockFencedEdits = 1;   // the next key was already on its way: the first try is refused, the fix waits
        foreach (char c in "I saw teh ") { h.Clock.Advance(20); h.Engine.OnInput(h.Ed.TypeChar(c)); }
        Assert.True(h.Engine.InstantFixPending, $"queued={h.Engine.QueuedWrites} text=[{h.Text}] drop={h.Engine.LastDropReason}");    // Enter now would wait for it
        h.Wait(300);
        Assert.False(h.Engine.InstantFixPending);
        Assert.Equal("I saw the ", h.Text);
    }

    [Fact]
    public void R4_6_D156_TheWordEnterWouldFinishIsFixedBeforeTheEnterGoes()
    {
        // Stress, TinyMCE: "provkded." then Enter; Enter itself finished the word, so the fix was placed across the new
        // line and the break was lost ("provided.Dear"). Now the word is fixed while Enter waits, then Enter goes.
        var h = new Harness();
        foreach (char c in "I saw teh.") { h.Clock.Advance(40); h.Engine.OnInput(h.Ed.TypeChar(c)); }
        Assert.True(h.Engine.WordAtEndWouldBeFixed());   // so Enter is held
        Assert.True(h.Engine.FinishWordForEnter());       // the held Enter's word, fixed on its own line
        h.Wait(200);
        Assert.Equal("I saw the.", h.Text);
        h.Type("\nNext line ");                           // the Enter let go, and typing on
        h.Wait(300);
        Assert.Equal("I saw the.\nNext line ", h.Text);   // the break is there, the word fixed once
    }

    [Fact]
    public void R4_6_D157_AnInstantFixIsNeverWrittenAcrossALineBreak()
    {
        // E2E, CKEditor: the fix couldn't be placed before Enter, landed after it, and the next line came out "HIi".
        var h = new Harness();
        foreach (char c in "I saw teh\n") { h.Clock.Advance(40); h.Engine.OnInput(h.Ed.TypeChar(c)); }   // Enter not held
        h.Wait(300);
        Assert.Equal("I saw teh\n", h.Text);   // left as typed: a miss, never damage
        Assert.Equal("instant-across-line", h.Engine.LastDropReason);
    }

    [Fact]
    public void R4_6_D156_AWordThatNeedsNoFixDoesNotHoldEnter()
    {
        var h = new Harness();
        foreach (char c in "I saw the.") { h.Clock.Advance(40); h.Engine.OnInput(h.Ed.TypeChar(c)); }
        Assert.False(h.Engine.WordAtEndWouldBeFixed());
        Assert.False(h.Engine.FinishWordForEnter());
    }

    [Fact]
    public void R4_6_D154_HeldEnterChecksTheLineNowAndSaysWhenItsFixesAreIn()
    {
        var h = new Harness(model: s => s.Replace("by th harbour", "by the harbour"), latencyMs: 300);
        h.Type("Fish and chips by th harbour", msPerKey: 40);
        Assert.False(h.Engine.LineFixesPending);   // no pause yet: nothing asked
        h.Engine.CheckLineNow();                    // Enter held: ask straight away
        Assert.True(h.Engine.LineFixesPending);
        for (int i = 0; i < 80 && h.Engine.LineFixesPending; i++) h.Wait(25);
        Assert.False(h.Engine.LineFixesPending);
        Assert.Equal("Fish and chips by the harbour", h.Text);
    }

    [Theory]
    [InlineData("Did yo uget a chance to review my last email?", true)]     // the user's Intercom email (shape)
    [InlineData("Thas for and updates.", true)]
    [InlineData("Best wsihes,", true)]
    [InlineData("Best wsihes", true)]                                        // the word being typed counts too
    [InlineData("Hi Sarah, thanks for the quick reply.", false)]
    [InlineData("Thanks Marta, see you on Monday at 10:30", false)]         // names and times aren't typos
    [InlineData("Hola Marta, nos vemos en la oficina el martes.", false)]   // another language
    [InlineData("Fixed teh\nAll good here", false)]                          // only the line being typed
    public void R4_6_D254_ALineWithALikelyTypoIsSeen(string typed, bool expected)
    {
        var h = new Harness(model: s => s, latencyMs: 50);
        h.Type(typed);
        Assert.Equal(expected, h.Engine.LineHasLikelyTypo());
    }

    [Fact]
    public void R4_6_D254_EnterHeldForTheLinesFixesLetsThemLandOnTheirOwnLine()
    {
        // The user's Intercom email (made-up twin): each line ended with Enter straight away and none was fixed. What the
        // input loop does when Enter comes on such a line: the line goes to the AI now, Enter waits until its fix is in.
        var h = new Harness(model: s => s.Replace("yo uget", "you get"), latencyMs: 300);
        h.Type("Did yo uget a chance to review my last email?");
        Assert.True(h.Engine.LineHasLikelyTypo());
        h.Engine.CheckLineNow();
        for (int t = 0; t < 1200 && h.Engine.LineFixesPending; t += 25) { h.Clock.Advance(25); h.Engine.Tick(); }
        Assert.False(h.Engine.LineFixesPending);
        Assert.Equal("Did you get a chance to review my last email?", h.Text);   // written before the line break
        h.Type("\n\nThanks");
        Assert.Equal("Did you get a chance to review my last email?\n\nThanks", h.Text);
    }

    [Theory]
    [InlineData(1, "can we meet at the office?\nI think yes\nOK sounds good\n")]
    [InlineData(0, "can we meet at the offcie?\nI think yes\nOK sounds good\n")]
    public void R4_6_D257_AFastNewLineAfterTheFieldChangedSomethingKeepsTheLinesAbove(int keepLines, string want)
    {
        // User: "if I type quickly and just make new lines ... after the third or fourth one, previous lines get forgotten
        // about". The field changed a word on its own ("ok" -> "OK", as Edge or Word do), the record started again from
        // what the field showed, and only the line being typed was kept: the fix on the first line was never written.
        try
        {
            Core.Learning.Tunables.Apply(new Dictionary<string, double> { ["Session.ResyncKeepsLines"] = keepLines, ["Enter.LineHoldMs"] = 0 });
            var h = new Harness(model: s => s.Replace("offcie", "office"), latencyMs: 2500);
            h.Ed.CanPlaceCaret = true;
            h.Ed.HostAutocorrect = w => w == "ok" ? "OK" : null;
            h.Type("can we meet at the offcie?\nI think yes\nok sounds good\n", msPerKey: 60);
            h.Wait(6000);
            Assert.Equal(want, h.Text);
        }
        finally { Core.Learning.Tunables.Apply(null); }
    }
}
