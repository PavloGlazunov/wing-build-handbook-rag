namespace WingBuildHandbook.Core.Usage;

/// <summary>US dollars per million tokens for the configured model, taken from the provider's price list.</summary>
public sealed class ClaudePricing
{
    public decimal InputPerMTok { get; set; }
    public decimal OutputPerMTok { get; set; }

    /// <summary>Price of a prompt-cache read; when unset, 0.1x the input price. Models differ (Opus 5.5: 0.05x).</summary>
    public decimal? CacheReadPerMTok { get; set; }

    /// <summary>Price of a 5-minute prompt-cache write; when unset, 1.25x the input price.</summary>
    public decimal? CacheWritePerMTok { get; set; }
}
