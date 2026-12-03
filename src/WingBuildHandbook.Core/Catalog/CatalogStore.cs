using System.Text.Json;

using WingBuildHandbook.Domain.Catalog;

namespace WingBuildHandbook.Core.Catalog;

/// <summary>In-memory catalog loaded from data/catalog/*.json. Fails loudly on any invalid file.</summary>
public sealed class CatalogStore
{
    private readonly Dictionary<string, Component> _byId;

    private CatalogStore(Dictionary<string, Component> byId) => _byId = byId;

    public IReadOnlyList<Component> All => _byId.Values.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToList();

    public static CatalogStore Load(string catalogDir)
    {
        var byId = new Dictionary<string, Component>(StringComparer.OrdinalIgnoreCase);
        if (!Directory.Exists(catalogDir)) return new CatalogStore(byId);

        foreach (var file in Directory.EnumerateFiles(catalogDir, "*.json").Order(StringComparer.OrdinalIgnoreCase))
        {
            Component component;
            try
            {
                component = CatalogJson.Deserialize(File.ReadAllText(file));
            }
            catch (JsonException e)
            {
                throw new InvalidDataException($"Invalid catalog file {Path.GetFileName(file)}: {e.Message}", e);
            }

            var expectedId = Path.GetFileNameWithoutExtension(file);
            if (!string.Equals(component.Id, expectedId, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Invalid catalog file {Path.GetFileName(file)}: id '{component.Id}' does not match the file name '{expectedId}'");

            byId[component.Id] = component;
        }
        return new CatalogStore(byId);
    }

    public Component? Get(string id) => _byId.GetValueOrDefault(id);

    public IReadOnlyList<Component> Find(ComponentQuery query) =>
        All.Where(query.Matches).ToList();
}
