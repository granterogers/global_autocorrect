using GlobalAutocorrect.Core.Tests.Simulated;
using Xunit;

namespace GlobalAutocorrect.Core.Tests.Engine;

/// <summary>
/// D238 (user: "typing is still stuck and slow to see the letter that I type"): the keyboard hook runs in the app's own
/// process, so the garbage the engine makes per key turns into collections that hold every key. The check made at each key
/// for Enter (D156) weighed the whole paragraph's language with both dictionaries at every key: 74 KB a key for this
/// paragraph with Spanish loaded (28 KB now), and up to about 190 KB on a longer one. The language is now worked out once per word.
/// </summary>
[Collection("Tunables")]
public sealed class KeyCostTests
{
    private static readonly Lazy<Core.Instant.SymSpellSuggester> Suggester = new(() => Core.Instant.SymSpellSuggester.FromAssets(Instant.HunspellTests.Assets()));

    [Fact]
    public void R10_2_D238_TheCheckAtEachKeyWeighsTheLanguageOncePerWord()
    {
        var h = new Harness(suggester: Suggester.Value, spanish: true);
        const string para = "Hi Sarah, thanks for getting back to me so quickly about the quarterly planning session next week. I have had a look at the draft agenda and I think we should move the budget review to the morning, because the finance team will only be available until lunchtime. ";
        h.Type(para);   // warm up: the dictionaries' first use
        long bytes = 0;
        int keys = 0;
        foreach (char c in para + para)
        {
            h.Engine.OnInput(h.Ed.TypeChar(c));
            long before = GC.GetAllocatedBytesForCurrentThread();
            h.Engine.WordAtEndWouldBeFixed();
            bytes += GC.GetAllocatedBytesForCurrentThread() - before;
            keys++;
            h.Clock.Advance(80);
            h.Engine.Tick();
        }
        Assert.True(bytes / keys < 45_000, $"{bytes / keys / 1024} KB a key for the Enter check (budget 44 KB; it was 74 KB before D238)");
    }

    /// <summary>D254: the check for a likely typo on the line (for Enter's line hold) costs little at each key, however long the line.</summary>
    [Fact]
    public void R10_2_D254_TheLineTypoCheckAtEachKeyIsCheap()
    {
        var h = new Harness(model: s => s, latencyMs: 50, suggester: Suggester.Value, spanish: true);
        const string para = "Hi Sarah, thanks for getting back to me so quickly about the quarterly planning session next week. I have had a look at the draft agenda and I think we should move the budget review to the morning, because the finance team will only be available until lunchtime. ";
        h.Type(para);
        long bytes = 0;
        int keys = 0;
        foreach (char c in para + para)
        {
            h.Engine.OnInput(h.Ed.TypeChar(c));
            long before = GC.GetAllocatedBytesForCurrentThread();
            h.Engine.LineHasLikelyTypo();
            bytes += GC.GetAllocatedBytesForCurrentThread() - before;
            keys++;
            h.Clock.Advance(80);
            h.Engine.Tick();
        }
        Assert.True(bytes / keys < 8_000, $"{bytes / keys / 1024.0:F1} KB a key for the line check (budget 8 KB)");
    }
}
