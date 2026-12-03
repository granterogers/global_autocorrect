using GlobalAutocorrect.Core.Instant;
using GlobalAutocorrect.Core.Learning;
using GlobalAutocorrect.Core.Tests.EvalData;
using GlobalAutocorrect.Core.Text;
using Xunit;

namespace GlobalAutocorrect.Core.Tests.Text;

/// <summary>
/// D196, D197: found by the generated messages (D195), which type emails, lists and chat the way people do. The model is
/// asked about a line on its own, so it ends "Thanks again," with a full stop and writes a list item as a sentence.
/// </summary>
[Collection("Tunables")]
public sealed class LineShapeRulesTests
{
    private static readonly HunspellSpellChecker Speller = HunspellSpellChecker.FromAssets(Path.Combine(EvalDataFiles.RepoRoot(), "assets"));
    private static EditRules Rules() => new(new EditRuleSettings { MaxChangedWordRatio = 0.4, MaxNormalisedDistance = 0.45 }, Speller, _ => false);

    private static string After(string typed, string model)
    {
        var r = Rules().Filter(typed, model, WordDiff.Compute(typed, model));
        return TextEdit.ApplyAll(typed, r.Accepted);
    }

    [Theory]
    [InlineData("Tuanks again,", "Thanks again.", "Thanks again,")]
    [InlineData("Kind regards,", "Kind regards.", "Kind regards,")]
    [InlineData("Hi Sarah,", "Hi Sarah.", "Hi Sarah,")]
    [InlineData("A few things for tmorrow:", "A few things for tomorrow.", "A few things for tomorrow:")]
    [InlineData("Thank you,\nKate", "Thank you\nKate", "Thank you,\nKate")]
    public void R4_5_D196_AMarkEndingALineIsTheWriters(string typed, string model, string expected) =>
        Assert.Equal(expected, After(typed, model));

    [Fact]
    public void R4_5_D196_ACommaInsideALineCanStillBeFixed()
    {
        // Only the line's last mark is kept: ordinary punctuation fixes elsewhere are unchanged (4.5.a).
        Assert.Equal("Thanks, see you then,", After("Thanks , see you then,", "Thanks, see you then."));
    }

    [Theory]
    [InlineData("- print the agenda", "Print the agenda", "- print the agenda")]
    [InlineData("- fix the broken lnik", "Fix the broken link", "- fix the broken link")]
    [InlineData("- cloeltc the parcel", "Collect the parcel", "- cloeltc the parcel")]   // refused whole: a miss, never the bullet
    public void R4_5_D197_ACapitalFixNeverTakesTheListBullet(string typed, string model, string expected) =>
        Assert.Equal(expected, After(typed, model));

    [Theory]
    [InlineData("\t- ordefr more paper", "\tOrder more paper", "\t- ordefr more paper")]      // after a Tab
    [InlineData("  * fix the lnik", "  Fix the lnik", "  * fix the lnik")]                   // after spaces
    [InlineData("1. send the sildes", "Send the slides", "1. send the sildes")]              // numbered
    [InlineData("b) chase the invocie", "Chase the invoice", "b) chase the invocie")]        // lettered
    [InlineData("(ii) book the rooom", "Book the room", "(ii) book the rooom")]              // roman
    [InlineData("1. send the sildes", "1. send the slides", "1. send the slides")]           // the marker kept: fixed
    public void R4_5_D209_NoFixRemovesAListMarker(string typed, string model, string expected) =>
        Assert.Equal(expected, After(typed, model));

    [Theory]
    [InlineData("order more paper & for the priner", "order more paper for the printer", "order more paper & for the printer")]
    [InlineData("the worktop is 👍 2.4 metres lnog", "the worktop is 2.4 metres long", "the worktop is 👍 2.4 metres long")]
    [InlineData("it would be gret \"great\" to call", "it would be great \"great to call", "it would be gret \"great\" to call")]   // D210: nothing half-done
    [InlineData("see the [draft] reprot", "see the draft report", "see the [draft] reprot")]   // a miss: the model rewrote too much of the line
    public void R4_5_D209_ASymbolTheUserTypedStays(string typed, string model, string expected) =>
        Assert.Equal(expected, After(typed, model));

    [Theory]
    [InlineData("anyone fancy a pint TODO: at the pbu", "anyone fancy a pint to do at the pub", "anyone fancy a pint TODO: at the pub")]
    [InlineData("reply ASAP to the custmer", "reply asap to the customer", "reply ASAP to the customer")]
    [InlineData("this is UGRENT now", "this is URGENT now", "this is URGENT now")]   // a typo in capitals: fixed in capitals
    public void R4_5_D211_AWordTypedInCapitalsStaysInCapitals(string typed, string model, string expected) =>
        Assert.Equal(expected, After(typed, model));

    [Theory]
    [InlineData("Minutew Of The Board Meeting", "Minutes of the Board Meeting", "Minutes Of The Board Meeting")]
    [InlineData("Agenda For The Team Away Dya", "Agenda for the Team Away Day", "Agenda For The Team Away Day")]
    [InlineData("Hi Sam,\nNotes From The Planning Sesion", "Hi Sam,\nNotes from the Planning Session", "Hi Sam,\nNotes From The Planning Session")]
    [InlineData("I saw it and The report was late", "I saw it and the report was late", "I saw it and the report was late")]   // a stray capital in a sentence: still fixed
    public void R4_5_D213_ALineInTitleCaseKeepsItsCapitals(string typed, string model, string expected) =>
        Assert.Equal(expected, After(typed, model));

    [Theory]
    [InlineData("Shlal we meet at the café", "Shall we meet at the cafe", "Shall we meet at the café")]
    [InlineData("that was naïve of me, sorry", "that was naive of me, sorry", "that was naïve of me, sorry")]
    [InlineData("That was a bit naïve of me, sory", "That was a bit nave of me, sorry", "That was a bit naïve of me, sorry")]   // the letter taken too
    [InlineData("Day\tRoom\tTime", "Day Room Time", "Day\tRoom\tTime")]   // a table row's Tabs
    [InlineData("Paper\t12\t£4.50 and pnes", "Paper 12 £4.50 and pens", "Paper\t12\t£4.50 and pens")]
    public void R4_5_D213_AccentsAndTabsTheUserTypedStay(string typed, string model, string expected) =>
        Assert.Equal(expected, After(typed, model));

    [Theory]
    [InlineData("résumé")]
    [InlineData("café")]
    [InlineData("jalapeño")]
    public void R4_3_D213_TheInstantLayerLeavesAccentedWordsAlone(string word)
    {
        var h = new Simulated.Harness(model: s => s, latencyMs: 50);
        h.Type($"I sent the {word} ");
        h.Wait(3000);
        Assert.Equal($"I sent the {word} ", h.Text);
    }

    [Fact]
    public void R4_5_D196_D197_TheBrainCanSwitchThemOff()
    {
        try
        {
            Tunables.Apply(new Dictionary<string, double> { ["Rules.KeepLineEndMark"] = 0, ["Rules.CapitalisationOnlyCase"] = 0 });
            Assert.Equal("Thanks again.", After("Tuanks again,", "Thanks again."));
            Assert.Equal("Print the agenda", After("- print the agenda", "Print the agenda"));
        }
        finally { Tunables.Apply(null); }
    }
}
