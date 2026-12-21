using FluentAssertions;
using WingBuildHandbook.Core.VectorStore;

namespace WingBuildHandbook.Tests.VectorStore;

public class DeterministicGuidTests
{
    [Fact]
    public void FromString_SameInput_ReturnsSameGuid()
    {
        // Arrange
        const string input = "a.pdf#3";

        // Act
        var first = DeterministicGuid.FromString(input);
        var second = DeterministicGuid.FromString(input);

        // Assert
        first.Should().Be(second);
    }

    [Fact]
    public void FromString_DifferentInput_ReturnsDifferentGuid()
    {
        // Arrange
        const string first = "a.pdf#3";
        const string second = "a.pdf#4";

        // Act
        var firstGuid = DeterministicGuid.FromString(first);
        var secondGuid = DeterministicGuid.FromString(second);

        // Assert
        firstGuid.Should().NotBe(secondGuid);
    }

    [Fact]
    public void FromString_AnyInput_SetsVersionNibbleToFiveAndRfc4122Variant()
    {
        // Arrange
        const string input = "anything";

        // Act
        var text = DeterministicGuid.FromString(input).ToString("D");

        // Assert
        text[14].Should().Be('5');          // xxxxxxxx-xxxx-5xxx-...
        "89ab".Should().Contain(text[19].ToString()); // RFC 4122 variant
    }
}
