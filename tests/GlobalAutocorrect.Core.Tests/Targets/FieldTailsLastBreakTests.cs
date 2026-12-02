using GlobalAutocorrect.Core.Learning;
using GlobalAutocorrect.Core.Targets;
using Xunit;

namespace GlobalAutocorrect.Core.Tests.Targets;

/// <summary>
/// D201 (sandbox, Edge's ProseMirror, the generated messages of D195): "Welcoke aboard!" then Enter; the fix for
/// "Welcoke" came after the Enter, and Chromium's text before the caret, at the start of the new empty paragraph, had no
/// line break at the end. The typed tail " aboard!⏎" was never found, so every fix for the line above was refused.
/// </summary>
[Collection("Tunables")]
public sealed class FieldTailsLastBreakTests : IDisposable
{
    // Off by default (the caret couldn't be brought back there safely, sandbox round 9); these test it switched on.
    public FieldTailsLastBreakTests() => Tunables.Apply(new Dictionary<string, double> { ["Place.TailWithoutLastBreak"] = 1 });
    public void Dispose() => Tunables.Apply(null);

    [Fact]
    public void R4_6_D201_ATailEndingInALineBreakIsFoundWhenTheFieldLeavesTheBreakOut()
    {
        Assert.Equal([" aboard!"], TextNorm.FieldTails("Welcoke aboard!", "Welcoke", " aboard!\n"));
        Assert.Equal([" regards,\nMatt"], TextNorm.FieldTails("Hi!\nKnid regards,\nMatt", "Knid", " regards,\nMatt\n"));
    }

    [Fact]
    public void R4_6_D201_WhenTheBreakIsThereItIsUsedAsBefore()
    {
        Assert.Equal([" aboard!\n"], TextNorm.FieldTails("Welcoke aboard!\n", "Welcoke", " aboard!\n"));
    }

    [Fact]
    public void R4_6_D201_TheWordMustStillBeRightBeforeTheTail()
    {
        Assert.Empty(TextNorm.FieldTails("Welcome aboard!", "Welcoke", " aboard!\n"));   // the field has another word there
        Assert.Empty(TextNorm.FieldTails("Welcoke aboard", "Welcoke", " aboard!\n"));    // the tail isn't there
    }

    [Fact]
    public void R4_6_D201_ItIsOffUnlessTheBrainSwitchesItOn()
    {
        Tunables.Apply(null);
        Assert.Empty(TextNorm.FieldTails("Welcoke aboard!", "Welcoke", " aboard!\n"));
    }
}
