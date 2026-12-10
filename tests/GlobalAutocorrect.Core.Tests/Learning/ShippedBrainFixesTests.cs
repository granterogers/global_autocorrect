using GlobalAutocorrect.Core.Engine;
using GlobalAutocorrect.Core.Instant;
using GlobalAutocorrect.Core.Learning;
using GlobalAutocorrect.Core.Tests.EvalData;
using GlobalAutocorrect.Core.Tests.Instant;
using GlobalAutocorrect.Core.Tests.Simulated;
using Xunit;

namespace GlobalAutocorrect.Core.Tests.Learning;

/// <summary>
/// D247: sign-off slips from the stress runs, typed through the engine with the shipped brain, the real speller and the
/// real suggester. "Cheesr," (the last two letters swapped) became "Cheese,", the commonest word one change away: a brain
/// fix. "vBest," (a neighbouring key before the capital) was protected as code and left: a rule (Instant.StrayBeforeCapital).
/// Was: fixes the shipped brain makes, typed through the engine with the real speller and suggester. "Cheesr," (a sign-off
/// with its last two letters swapped) became "Cheese,": the suggester's commonest word one change away.
/// </summary>
[Collection("Tunables")]
public sealed class ShippedBrainFixesTests
{
    private static readonly Lazy<SymSpellSuggester> Suggester = new(() => SymSpellSuggester.FromAssets(HunspellTests.Assets()));

    [Theory]
    [InlineData("Thanks for that.\nCheesr,\nSam", "Thanks for that.\nCheers,\nSam")]
    [InlineData("Thanks for that.\nvBest,\nSam", "Thanks for that.\nBest,\nSam")]
    public void R4_3_D247_TheShippedBrainsFixes(string typed, string meant)
    {
        var brain = Brain.Parse(File.ReadAllText(Path.Combine(EvalDataFiles.RepoRoot(), "brain", "brain.json")))!;
        try
        {
            WordLists.Apply(brain.Words);
            var h = new Harness(options: new EngineOptions(), suggester: Suggester.Value);
            h.Type(typed);
            h.Wait(2000);
            Assert.Equal(meant, h.Text);
        }
        finally { WordLists.Apply(null); }
    }

    [Theory]
    [InlineData("vBest", true)]
    [InlineData("bBest", true)]
    [InlineData("nHi", true)]
    [InlineData("iPhone", false)]   // i and p are not neighbours: a name, left alone
    [InlineData("eBay", false)]
    [InlineData("toString", false)]
    [InlineData("vBEST", false)]
    [InlineData("vBestOf", false)]
    public void R4_3_D247_OnlyAStrayNeighbourKeyBeforeTheCapitalIsASlip(string word, bool slip)
    {
        Assert.Equal(slip, GlobalAutocorrect.Core.Text.Tokeniser.StrayKeyBeforeCapital(word));
        Assert.Equal(!slip, GlobalAutocorrect.Core.Text.Tokeniser.Tokenise(word)[0].IsProtected);
    }

    [Fact]
    public void R4_3_D247_TheSwitchLeavesItAsCode()
    {
        try
        {
            Tunables.Apply(new Dictionary<string, double> { ["Instant.StrayBeforeCapital"] = 0 });
            Assert.True(GlobalAutocorrect.Core.Text.Tokeniser.Tokenise("vBest")[0].IsProtected);
        }
        finally { Tunables.Apply(null); }
    }
}
