using FluentAssertions;

namespace WingBuildHandbook.Tests;

public class SmokeTests
{
    [Fact]
    public void Smoke_SolutionBuilds_ReturnsTrue()
    {
        // Arrange
        var solutionBuilds = true;

        // Act
        var result = solutionBuilds;

        // Assert
        result.Should().BeTrue();
    }
}
