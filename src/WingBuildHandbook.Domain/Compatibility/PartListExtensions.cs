using WingBuildHandbook.Domain.Catalog;

namespace WingBuildHandbook.Domain.Compatibility;

public static class PartListExtensions
{
    /// <summary>The first listed part of the type, or null; quantities are the caller's business.</summary>
    public static Component? FirstOfType(this IEnumerable<PartQty> parts, ComponentType type) =>
        parts.FirstOrDefault(p => p.Component.Type == type)?.Component;
}
