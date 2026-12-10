using GlobalAutocorrect.Core.Tests.Simulated;
using Xunit;

namespace GlobalAutocorrect.Core.Tests.Engine;

/// <summary>D246: the model's edits that were refused are reported with reason codes and counts, never text (8.6).</summary>
public sealed class AiRefusedTests
{
    [Fact]
    public void R8_6_D246_ARefusedAnswerIsReportedWithoutItsText()
    {
        var h = new Harness(_ => "Completely different words were returned by the model here.");
        var seen = new List<string>();
        h.Engine.AiRefused += seen.Add;
        h.Type("The quarterly numbers look fine to me overall. ");
        h.Wait(3000);
        Assert.Equal("The quarterly numbers look fine to me overall. ", h.Text);
        string line = Assert.Single(seen);
        Assert.Contains("lang=en", line);
        Assert.Contains("whole:", line);
        foreach (var w in "The quarterly numbers look fine overall Completely different words returned model".Split(' '))
            Assert.DoesNotContain(w, line, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void R8_6_D246_NothingIsReportedWhenEveryEditIsWritten()
    {
        var h = new Harness(s => s.Replace("teh", "the"));
        var seen = new List<string>();
        h.Engine.AiRefused += seen.Add;
        h.Type("I sent teh report to the team this morning. ");
        h.Wait(3000);
        Assert.Empty(seen);
    }
}
