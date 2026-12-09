using GlobalAutocorrect.Core.Instant;
using GlobalAutocorrect.Core.Tests.Simulated;
using Xunit;

namespace GlobalAutocorrect.Core.Tests.Language;

/// <summary>
/// D231 (GitHub's E2E: peak memory about 210 MB before D220, 360 MB after): the Spanish suggester loads when Spanish is
/// first corrected, never for English typing, and no key waits for it.
/// </summary>
public sealed class SpanishOnDemandTests
{
    [Fact]
    public void R10_2_D231_EnglishTypingNeverLoadsTheSpanishSuggester()
    {
        int loads = 0;
        var lazy = new LazySuggester(() => { Interlocked.Increment(ref loads); return SpanishAssets.Suggester; });
        var h = new Harness(model: s => s.Replace("tomorow", "tomorrow"), latencyMs: 50, suggester: SpanishAssets.English, spanish: true, spanishSuggester: lazy);
        h.Type("I will send the report tomorow and call you after lunch. Thanks for waiting. ");
        h.Wait(3000);
        Assert.Equal(0, loads);
        Assert.False(lazy.Loaded);
    }

    [Fact]
    public void R10_2_D231_SpanishLoadsItInTheBackgroundAndItIsUsedOnceThere()
    {
        int loads = 0;
        var lazy = new LazySuggester(() => { Interlocked.Increment(ref loads); return SpanishAssets.Suggester; });
        var h = new Harness(model: s => s, latencyMs: 50, suggester: SpanishAssets.English, spanish: true, spanishSuggester: lazy);
        h.Type("Necesito el informe tambien para el lunes. ");
        h.Wait(500);
        Assert.True(lazy.WaitLoaded(30_000));
        Assert.Equal(1, loads);
        h.Type("Gracias tambien por todo. ");
        h.Wait(3000);
        Assert.EndsWith("Gracias también por todo. ", h.Text);
    }

    [Fact]
    public void R10_2_D231_TheFirstAskAnswersAtOnceWithNothing()
    {
        var gate = new ManualResetEventSlim(false);
        var lazy = new LazySuggester(() => { gate.Wait(5000); return SpanishAssets.Suggester; });
        var t = System.Diagnostics.Stopwatch.StartNew();
        Assert.Empty(lazy.Lookup("tambien"));
        Assert.True(t.ElapsedMilliseconds < 200, $"the first ask took {t.ElapsedMilliseconds} ms");
        gate.Set();
        Assert.True(lazy.WaitLoaded(30_000));
        Assert.NotEmpty(lazy.Lookup("tambien"));
    }

    /// <summary>
    /// D244 (GitHub's lag test: a 243 ms collection pause as the suggester loaded, a key 110 ms late): the load waits for
    /// a pause in the typing, whether a word asked for it or the app warmed it ahead of use; asks meanwhile get nothing.
    /// </summary>
    [Fact]
    public void R10_2_D244_ALoadWaitsUntilTheUserStopsTyping()
    {
        bool typing = true;
        int loads = 0;
        var lazy = new LazySuggester(() => { Interlocked.Increment(ref loads); return SpanishAssets.Suggester; }) { QuietHere = () => !Volatile.Read(ref typing) };
        lazy.Warm();
        Assert.Empty(lazy.Lookup("tambien"));
        Thread.Sleep(400);
        Assert.Equal(0, Volatile.Read(ref loads));   // still typing: not built yet
        Volatile.Write(ref typing, false);
        Assert.True(lazy.WaitLoaded(30_000));
        Assert.Equal(1, loads);
        Assert.NotEmpty(lazy.Lookup("tambien"));
    }
}
