using System.Text.Json;
using System.Text.Json.Serialization;

namespace WingBuildHandbook.Domain.Catalog;

/// <summary>Single JSON convention for catalog files: camelCase, enums as names, nulls written, indented.</summary>
public static class CatalogJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string Serialize(Component component) => JsonSerializer.Serialize(component, Options);

    public static Component Deserialize(string json) =>
        JsonSerializer.Deserialize<Component>(json, Options) ?? throw new JsonException("JSON document is null");
}
