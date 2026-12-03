using GlobalAutocorrect.Core.Tests.Simulated;
using Xunit;

namespace GlobalAutocorrect.Core.Tests.Engine;

/// <summary>
/// D206, D213 (GitHub's app run: the app used 5-6% of a core at rest after typing in LibreOffice and Firefox, against a 3%
/// budget): the engine ticks every 25 ms, and each tick spell-checked every finished sentence again for D49's look-back
/// (177 us a tick on a fast PC after three long sentences). A record that turned up nothing is not checked again until it
/// changes.
/// </summary>
public sealed class RestCostTests
{
    [Fact]
    public void R5_6_D213_TheEngineDoesAlmostNothingAtRest()
    {
        var h = new Harness(model: s => s, latencyMs: 50);
        const string para = "Hello, I'd like to book a double room for two nights from 21 June for a conference in Edinburgh. Could you confirm the price including breakfast? ";
        h.Type(para + para + para);
        h.Wait(10_000);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 400; i++) { h.Clock.Advance(25); h.Engine.Tick(); }
        double usPerTick = sw.Elapsed.TotalMilliseconds * 1000 / 400;
        Assert.True(usPerTick < 40, $"{usPerTick:F1} us a tick at rest (budget 40; it was 177 before D213)");
    }
}
