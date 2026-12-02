using System.Text.RegularExpressions;

namespace WingBuildHandbook.Core.Ingest;

/// <summary>Turns a datasheet folder name into a stable catalog id: lowercase kebab-case.</summary>
public static partial class ComponentIdNormalizer
{
    public static string Normalize(string folderName) =>
        NonAlphanumeric().Replace(folderName.ToLowerInvariant(), "-").Trim('-');

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NonAlphanumeric();
}
