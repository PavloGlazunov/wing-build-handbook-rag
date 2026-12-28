using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

namespace WingBuildHandbook.Core.Targets;

/// <summary>data/targets/targets.json: the pinned iNav tag and the iNav target folder of each catalog component id (ids compared ignoring case).</summary>
public sealed class TargetMapping
{
    private readonly Dictionary<string, string> _targets;

    private TargetMapping(string inavTag, Dictionary<string, string> targets)
    {
        InavTag = inavTag;
        _targets = targets;
    }

    public string InavTag { get; }

    public IReadOnlyCollection<string> ComponentIds => [.. _targets.Keys.Order(StringComparer.OrdinalIgnoreCase)];

    public string? TargetFor(string componentId) => _targets.GetValueOrDefault(componentId);

    /// <summary>False with a one-line <paramref name="problem"/> when the JSON is malformed or lacks <c>inavTag</c> or <c>targets</c>.</summary>
    public static bool TryParse(string json, [NotNullWhen(true)] out TargetMapping? mapping, [NotNullWhen(false)] out string? problem)
    {
        mapping = null;
        try
        {
            var raw = JsonSerializer.Deserialize<Raw>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            if (string.IsNullOrWhiteSpace(raw?.InavTag)) problem = "targets.json has no \"inavTag\"";
            else if (raw.Targets is null) problem = "targets.json has no \"targets\"";
            else
            {
                mapping = new TargetMapping(raw.InavTag, new Dictionary<string, string>(raw.Targets, StringComparer.OrdinalIgnoreCase));
                problem = null;
            }
        }
        catch (JsonException e)
        {
            problem = $"targets.json is not valid: {e.Message}";
        }
        return mapping is not null;
    }

    private sealed record Raw(string? InavTag, Dictionary<string, string>? Targets);
}
