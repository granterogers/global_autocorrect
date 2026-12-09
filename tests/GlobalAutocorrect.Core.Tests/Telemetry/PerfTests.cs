using GlobalAutocorrect.Core.Prediction;
using GlobalAutocorrect.Core.Telemetry;
using Xunit;

namespace GlobalAutocorrect.Core.Tests.Telemetry;

/// <summary>D94, user request (2026-11-05): "keep track of performance, like memory usage... sometimes it takes ages
/// for me to type letters".</summary>
public sealed class PerfTests
{
    [Theory]
    [InlineData(5, 5, 250, true)]    // nothing typed since, and long enough (D242: 250 ms, was 90)
    [InlineData(5, 5, 120, false)]   // too soon: still typing (D242: a gap between ordinary keys)
    [InlineData(5, 6, 200, false)]   // another key came: that key predicts instead
    public void R7_1_D94_TheSuggestionReadsTheFieldOnlyOnceTypingPauses(long seq, long latest, long sinceMs, bool reads) =>
        Assert.Equal(reads, FieldCatchUp.Paused(seq, latest, sinceMs));

    [Fact]
    public void R7_1_D176_AWaitThatEndsJustBeforeItsTimeStillCountsAsThePause()
    {
        // The pause timer ended a moment early and the time was cut to whole ms: the last key got no suggestion (E2E).
        Assert.True(FieldCatchUp.Paused(7, 7, FieldCatchUp.PauseFor(false) - 1));
        Assert.True(FieldCatchUp.Paused(7, 7, FieldCatchUp.PauseFor(true) - 1, light: true));
        Assert.False(FieldCatchUp.Paused(7, 8, FieldCatchUp.PauseFor(false) + 100));   // a later key still predicts instead
    }

    [Fact]
    public void R8_6_D94_ThePerformanceLineHoldsNumbersOnlyAndSaysWhatWasSlow()
    {
        var t = new Timings();
        for (int i = 0; i < 100; i++) { t.Record("read", i < 90 ? 10 : 300); t.Record("key.hookDelay", 2); }
        var s = t.Snapshot();
        var a = new PerfSample(0, 200, 300, 0, 0, 0, 4500, 6000, 0, 0);
        var b = new PerfSample(60_000, 210, 310, 600, 5, 1, 4500, 5900, t.Total("read"), t.Total("key.hookDelay"));

        string line = PerfReport.Line(a, b, s["read"], s["key.hookDelay"]);
        Assert.StartsWith("perf: privateMB=210 ", line);
        Assert.Contains("readsPerMin=100 readsPerKey=1.00", line);
        Assert.EndsWith("SLOW reads-slow", line);        // 1 read in 10 took 300 ms
        Assert.DoesNotContain("keys-late", line);        // keys reached the app in 2 ms

        var idle = new PerfSample(120_000, 210, 310, 600, 5, 1, 4500, 5900, b.Reads, b.Keys);
        Assert.EndsWith(" ok", PerfReport.Line(b, idle, s["read"], s["key.hookDelay"]));   // old slow reads don't count again
    }

    [Fact]
    public void R8_6_D94_TotalsCountPastTheKeptSamples()
    {
        var t = new Timings();
        for (int i = 0; i < Timings.Keep + 5; i++) t.Record("read", 1);
        Assert.Equal(Timings.Keep + 5, t.Total("read"));
        Assert.Equal(Timings.Keep, t.Snapshot()["read"].Count);
    }

    [Fact]
    public void R8_6_D241_ThePerformanceLineSaysWhoseCpuItWas()
    {
        var t = new Timings();
        for (int i = 0; i < 20; i++) { t.Record("key.hookDelay", i == 19 ? 240 : 3); t.Record("keys.heldMs", 100); }
        var s = t.Snapshot();
        // A minute: the model used 4 cores' worth for a quarter of it on an 8-core PC; the PC was 60 % busy.
        var a = new PerfSample(0, 200, 300, 0, 0, 0, 4500, 6000, 0, 0, ModelCpuMs: 0, SystemBusyMs: 0, SystemTotalMs: 0);
        var b = new PerfSample(60_000, 200, 300, 0, 0, 0, 4500, 6000, 0, 20,
            ModelCpuMs: 60_000.0 * Environment.ProcessorCount / 10, SystemBusyMs: 600, SystemTotalMs: 1000);
        string line = PerfReport.Line(a, b, null, s["key.hookDelay"], s["keys.heldMs"]);
        Assert.Contains("modelCpuPct=10.0 systemCpuPct=60.0", line);
        Assert.Contains("keyDelayMax=240 heldP95=100 heldMax=100", line);
        Assert.DoesNotMatch("[A-Za-z]{2,}=[^0-9.-]", line.Replace("perf:", "").Replace(" ok", "").Replace(" SLOW ", " ").Split(" SLOW")[0]);
    }
}
