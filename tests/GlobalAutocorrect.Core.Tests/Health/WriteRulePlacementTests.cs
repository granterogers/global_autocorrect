using GlobalAutocorrect.Core.Health;
using Xunit;

namespace GlobalAutocorrect.Core.Tests.Health;

/// <summary>
/// D200 (sandbox, VS Code: a placed fix landed in the wrong place). A program the brain says how to write in is written
/// that way and never placed: VS Code and Obsidian show other apps only part of their text.
/// </summary>
public sealed class WriteRulePlacementTests
{
    [Fact]
    public void R4_6_D200_AProgramWithABrainWriteRuleIsNeverPlaced()
    {
        var health = new AppHealth();
        Assert.False(health.PlaceUnsafe("Code"));   // no rule: placing as before
        health.UseShipped(new Dictionary<string, AppStats>(), new Dictionary<string, string> { ["Code"] = "arrows", ["Obsidian"] = "retype" });
        Assert.True(health.PlaceUnsafe("Code"));
        Assert.True(health.PlaceUnsafe("code"));    // process names ignore case
        Assert.True(health.PlaceUnsafe("Obsidian"));
        Assert.False(health.PlaceUnsafe("msedge"));  // others unchanged
    }

    [Fact]
    public void R4_6_D201_ASameLineRuleKeepsFixesOnTheCaretsLine()
    {
        var health = new AppHealth();
        Assert.False(health.SameLineOnly("firefox"));
        health.UseShipped(new Dictionary<string, AppStats>(), new Dictionary<string, string> { ["firefox"] = "same-line", ["Code"] = "arrows" });
        Assert.True(health.SameLineOnly("firefox"));
        Assert.True(health.PlaceUnsafe("firefox"));
        Assert.False(health.SameLineOnly("Code"));      // "arrows" still reaches the line above
        Assert.False(health.ArrowsShaky("firefox"));    // same-line is written with arrows, not retyped
    }
}
