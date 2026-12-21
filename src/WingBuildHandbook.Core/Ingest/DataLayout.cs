namespace WingBuildHandbook.Core.Ingest;

/// <summary>
/// Folder conventions under the data root:
/// datasheets/&lt;component folder&gt;/*.{pdf,md,txt}, guides/*.{pdf,md,txt}, catalog/*.json, .cache/.
/// </summary>
public sealed class DataLayout(string root)
{
    private static readonly HashSet<string> Extensions = [with(StringComparer.OrdinalIgnoreCase), ".pdf", ".md", ".txt"];

    public string Root { get; } = root;
    public string DatasheetsDir => Path.Combine(Root, "datasheets");
    public string GuidesDir => Path.Combine(Root, "guides");
    public string CatalogDir => Path.Combine(Root, "catalog");
    public string CacheDir => Path.Combine(Root, ".cache");

    public IEnumerable<(string Path, DocType DocType, string? ComponentId)> EnumerateDocuments()
    {
        if (Directory.Exists(DatasheetsDir))
        {
            foreach (var folder in Directory.EnumerateDirectories(DatasheetsDir).Order(StringComparer.OrdinalIgnoreCase))
            {
                var componentId = ComponentIdNormalizer.Normalize(Path.GetFileName(folder));
                foreach (var file in Files(folder))
                    yield return (file, DocType.Datasheet, componentId);
            }
        }

        if (Directory.Exists(GuidesDir))
        {
            foreach (var file in Files(GuidesDir))
                yield return (file, DocType.Guide, null);
        }
    }

    public IEnumerable<string> DatasheetFolders() =>
        Directory.Exists(DatasheetsDir) ? Directory.EnumerateDirectories(DatasheetsDir).Order(StringComparer.OrdinalIgnoreCase) : [];

    public static IEnumerable<string> Files(string folder) =>
        Directory.EnumerateFiles(folder)
            .Where(f => Extensions.Contains(Path.GetExtension(f)))
            .Order(StringComparer.OrdinalIgnoreCase);
}
