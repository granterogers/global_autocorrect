using GlobalAutocorrect.Windows.Uia;
using Xunit;

namespace GlobalAutocorrect.Windows.Tests;

/// <summary>D199: Scintilla's caret is a byte position in the document's encoding (UTF-8 in Notepad++).</summary>
public sealed class NonUiaReadersTests
{
    [Theory]
    [InlineData("Best wishes", 4, true, 4)]           // plain ASCII: bytes are characters
    [InlineData("café time", 5, true, 4)]       // é is two bytes: byte 5 is just after it
    [InlineData("café time", 6, true, 5)]
    [InlineData("£300 budget", 2, true, 1)]      // £ is two bytes
    [InlineData("ok \U0001F600 yes", 7, true, 5)]    // an emoji is four bytes and two UTF-16 characters
    [InlineData("café", 5, true, 4)]             // the very end
    [InlineData("café", 4, true, -1)]            // inside a character: not a caret position
    [InlineData("café time", 5, false, 5)]       // a single-byte code page
    public void R10_6_D199_ScintillaBytePositionsBecomeCharacterPositions(string text, int bytePos, bool utf8, int expected) =>
        Assert.Equal(expected, NonUiaReaders.CharIndex(text, bytePos, utf8));
}
