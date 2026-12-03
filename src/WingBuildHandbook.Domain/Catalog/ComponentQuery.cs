namespace WingBuildHandbook.Domain.Catalog;

/// <summary>
/// Catalog filter. <see cref="Type"/> is mandatory; every other filter is ANDed. A component whose
/// relevant field is unknown (null) passes the filter — unknown is not a mismatch.
/// </summary>
public sealed record ComponentQuery(
    ComponentType Type,
    string? NameContains = null,
    double? MaxWeightGrams = null,
    VideoSystem? VideoSystem = null,
    FrequencyBand? FrequencyBand = null,
    string? Protocol = null,
    int? Cells = null)
{
    public bool Matches(Component c) =>
        c.Type == Type
        && (NameContains is null
            || c.Name.Contains(NameContains, StringComparison.OrdinalIgnoreCase)
            || c.Id.Contains(NameContains, StringComparison.OrdinalIgnoreCase))
        && (MaxWeightGrams is null || c.WeightGrams is null || c.WeightGrams <= MaxWeightGrams)
        && (VideoSystem is null || c.VideoSystem == VideoSystem)
        && (FrequencyBand is null || c.FrequencyBand == FrequencyBand)
        && (Protocol is null || c.HasProtocol(Protocol))
        && (Cells is null || ((c.CellsMin is null || c.CellsMin <= Cells) && (c.CellsMax is null || c.CellsMax >= Cells)));
}
