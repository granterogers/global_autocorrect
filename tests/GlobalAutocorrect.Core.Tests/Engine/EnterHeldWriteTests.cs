using GlobalAutocorrect.Core.Tests.Simulated;
using Xunit;

namespace GlobalAutocorrect.Core.Tests.Engine;

/// <summary>
/// D222 (human typist, CKEditor: Enter held 1.6 s): an AI write far back went while Enter was held for an instant fix
/// and kept Enter waiting past its budget. While Enter is held that way, only instant fixes are written.
/// </summary>
public sealed class EnterHeldWriteTests
{
    [Fact]
    public void R4_6_D222_NoAiWriteWhileEnterIsHeldForAnInstantFix()
    {
        bool held = true;
        var h = new Harness(model: s => s.Replace("went their", "went there"), latencyMs: 50);
        h.Engine.OnlyInstantNow = () => held;
        h.Type("We went their yesterday and stayed all day. ");
        h.Wait(2000);
        Assert.Equal("We went their yesterday and stayed all day. ", h.Text);
        held = false;
        h.Wait(2000);
        Assert.Equal("We went there yesterday and stayed all day. ", h.Text);
    }

    [Fact]
    public void R4_6_D222_InstantFixesStillGoWhileEnterIsHeld()
    {
        var h = new Harness(model: s => s, latencyMs: 50);
        h.Engine.OnlyInstantNow = () => true;
        h.Type("I saw teh report. ");
        h.Wait(500);
        Assert.Equal("I saw the report. ", h.Text);
    }
}
