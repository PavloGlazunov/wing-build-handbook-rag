using FluentAssertions;
using WingBuildHandbook.Core;

namespace WingBuildHandbook.Tests;

public class UntrustedTextTests
{
    [Fact]
    public void Clean_TextWithBracketsBackticksAndControlCharacters_ReturnsOneLineWithoutThem()
    {
        // Arrange
        const string text = "a\r\nb [c]  `d`\te";

        // Act
        var result = UntrustedText.Clean(text);

        // Assert
        result.Should().Be("a b c d e");
    }

    [Fact]
    public void Clean_TextLongerThanLength_CutsToGivenLengthAndMarksCut()
    {
        // Arrange
        var longText = new string('x', 70);

        // Act
        var cutByDefault = UntrustedText.Clean(longText);
        var cutToThree = UntrustedText.Clean("abcdef", 3);
        var fitsExactly = UntrustedText.Clean("abc", 3);

        // Assert
        cutByDefault.Should().Be(new string('x', 60) + "…");
        cutToThree.Should().Be("abc…");
        fitsExactly.Should().Be("abc");
    }
}
