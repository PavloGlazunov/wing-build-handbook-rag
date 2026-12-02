using FluentAssertions;
using WingBuildHandbook.Core.Usage;

namespace WingBuildHandbook.Tests.Claude;

public class TokenUsageTests
{
    [Fact]
    public void Usages_add_field_by_field()
    {
        var sum = new TokenUsage(10, 5, 100, 20) + new TokenUsage(1, 2, 3, 4);

        sum.Should().Be(new TokenUsage(11, 7, 103, 24));
    }

    [Fact]
    public void Cost_is_unknown_without_configured_prices() =>
        new TokenUsage(1_000_000, 1_000_000, 0, 0).Cost(null).Should().BeNull();

    [Fact]
    public void Cost_charges_cache_reads_at_a_tenth_and_cache_writes_at_a_quarter_more()
    {
        var pricing = new ClaudePricing { InputPerMTok = 10m, OutputPerMTok = 50m };

        var cost = new TokenUsage(Input: 1_000_000, Output: 1_000_000, CacheRead: 1_000_000, CacheWrite: 1_000_000).Cost(pricing);

        cost.Should().Be(10m + 50m + 1m + 12.5m);
    }

    [Fact]
    public void Configured_cache_prices_replace_the_default_multiples()
    {
        // Opus 5.5 on the Anthropic API: cache reads are 0.05x the input price, not 0.1x.
        var pricing = new ClaudePricing { InputPerMTok = 4m, OutputPerMTok = 20m, CacheReadPerMTok = 0.2m, CacheWritePerMTok = 5m };

        var cost = new TokenUsage(Input: 1_000_000, Output: 1_000_000, CacheRead: 1_000_000, CacheWrite: 1_000_000).Cost(pricing);

        cost.Should().Be(4m + 20m + 0.2m + 5m);
    }
}
