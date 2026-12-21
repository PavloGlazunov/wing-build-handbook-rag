using FluentAssertions;
using WingBuildHandbook.Core.Usage;

namespace WingBuildHandbook.Tests.Claude;

public class TokenUsageTests
{
    [Fact]
    public void Addition_TwoUsages_AddsFieldByField()
    {
        // Arrange
        var left = new TokenUsage(10, 5, 100, 20);
        var right = new TokenUsage(1, 2, 3, 4);

        // Act
        var sum = left + right;

        // Assert
        sum.Should().Be(new TokenUsage(11, 7, 103, 24));
    }

    [Fact]
    public void Cost_NoConfiguredPrices_ReturnsNull()
    {
        // Arrange
        var usage = new TokenUsage(1_000_000, 1_000_000, 0, 0);

        // Act
        var cost = usage.Cost(null);

        // Assert
        cost.Should().BeNull();
    }

    [Fact]
    public void Cost_DefaultCachePrices_ChargesReadsAtTenthAndWritesAtQuarterMore()
    {
        // Arrange
        var pricing = new ClaudePricing { InputPerMTok = 10m, OutputPerMTok = 50m };

        // Act
        var cost = new TokenUsage(Input: 1_000_000, Output: 1_000_000, CacheRead: 1_000_000, CacheWrite: 1_000_000).Cost(pricing);

        // Assert
        cost.Should().Be(10m + 50m + 1m + 12.5m);
    }

    [Fact]
    public void Cost_ConfiguredCachePrices_ReplaceDefaultMultiples()
    {
        // Arrange
        // Opus 5.5 on the Anthropic API: cache reads are 0.05x the input price, not 0.1x.
        var pricing = new ClaudePricing { InputPerMTok = 4m, OutputPerMTok = 20m, CacheReadPerMTok = 0.2m, CacheWritePerMTok = 5m };

        // Act
        var cost = new TokenUsage(Input: 1_000_000, Output: 1_000_000, CacheRead: 1_000_000, CacheWrite: 1_000_000).Cost(pricing);

        // Assert
        cost.Should().Be(4m + 20m + 0.2m + 5m);
    }
}
