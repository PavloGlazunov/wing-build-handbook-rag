namespace WingBuildHandbook.Core.Usage;

/// <summary>Token counts of one or more API responses.</summary>
public readonly record struct TokenUsage(long Input, long Output, long CacheRead, long CacheWrite)
{
    private const decimal CacheReadMultiplier = 0.1m;
    private const decimal CacheWriteMultiplier = 1.25m;
    private const decimal PerMillion = 1_000_000m;

    public static TokenUsage operator +(TokenUsage a, TokenUsage b) =>
        new(a.Input + b.Input, a.Output + b.Output, a.CacheRead + b.CacheRead, a.CacheWrite + b.CacheWrite);

    /// <summary>
    /// Dollars for these tokens, or null when no prices are configured. Cache reads and writes use their own prices when
    /// set, otherwise the usual multiples of the input price.
    /// </summary>
    public decimal? Cost(ClaudePricing? pricing)
    {
        if (pricing is null) return null;
        var input = pricing.InputPerMTok;
        return (Input * input
                + Output * pricing.OutputPerMTok
                + CacheRead * (pricing.CacheReadPerMTok ?? input * CacheReadMultiplier)
                + CacheWrite * (pricing.CacheWritePerMTok ?? input * CacheWriteMultiplier)) / PerMillion;
    }
}
