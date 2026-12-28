using FluentAssertions;
using WingBuildHandbook.Core.Targets;

namespace WingBuildHandbook.Tests.Targets;

public class TargetMappingTests
{
    [Fact]
    public void TargetFor_IdInOtherCase_FindsTarget()
    {
        // Arrange
        TargetMapping.TryParse("""{ "inavTag": "9.1.0", "targets": { "matek-f405-wte": "MATEKF405TE" } }""", out var mapping, out _);

        // Act
        var target = mapping!.TargetFor("MATEK-F405-WTE");

        // Assert
        target.Should().Be("MATEKF405TE");
        mapping.InavTag.Should().Be("9.1.0");
        mapping.ComponentIds.Should().Equal("matek-f405-wte");
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("""{ "targets": { "a": "B" } }""")]
    [InlineData("""{ "inavTag": "9.1.0" }""")]
    [InlineData("""{ "inavTag": "9.1.0", "targets": { "a": 5 } }""")]
    public void TryParse_MalformedOrIncomplete_ReturnsOneLineProblem(string json)
    {
        // Arrange

        // Act
        var ok = TargetMapping.TryParse(json, out var mapping, out var problem);

        // Assert
        ok.Should().BeFalse();
        mapping.Should().BeNull();
        problem.Should().StartWith("targets.json").And.NotContain("\n");
    }
}
