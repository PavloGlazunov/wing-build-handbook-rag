using System.Text.Json;

namespace WingBuildHandbook.Core.Agent;

/// <summary>Lenient argument readers for tool input: a missing property and an explicit null both mean "not given".</summary>
internal static class ToolArgs
{
    public static string? String(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    public static double? Double(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    /// <summary>A number the model sent as a whole number; a value outside the int range is cut to it instead of wrapping around.</summary>
    public static int? Int(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number
            ? (int)Math.Round(Math.Clamp(v.GetDouble(), int.MinValue, int.MaxValue))
            : null;

    /// <summary>For arguments whose schema says "0 = not given": zero and negative values read as missing.</summary>
    public static double? Positive(JsonElement e, string name) => Double(e, name) is { } v && v > 0 ? v : null;

    public static int? PositiveInt(JsonElement e, string name) => Int(e, name) is { } v && v > 0 ? v : null;

    public static TEnum? Enum<TEnum>(JsonElement e, string name) where TEnum : struct, System.Enum
    {
        var text = String(e, name);
        if (text is null) return null;
        return System.Enum.TryParse<TEnum>(text, ignoreCase: true, out var value)
            ? value
            : throw new ArgumentException($"'{text}' is not a valid {typeof(TEnum).Name}; expected one of {string.Join(", ", System.Enum.GetNames<TEnum>())}");
    }
}
