using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

using WingBuildHandbook.Domain.Catalog;

namespace WingBuildHandbook.Core.Extraction;

/// <summary>
/// Guard against numbers the extraction model made up or worked out itself. The extraction prompt says never to infer, and
/// this enforces it for the electrical and weight fields that rules and wiring rely on: a value that is not written as a number
/// anywhere in the document text is dropped (null, or the rail removed), so a rule reports Unknown instead of judging on it.
/// Counts (UARTs, outputs), cells and text fields are not checked: small integers occur in any document.
/// </summary>
public static partial class ExtractionCheck
{
    private static readonly string[] NumberFields = ["weightGrams", "inputVoltageMinV", "inputVoltageMaxV", "currentDrawA", "maxCurrentA"];

    /// <summary>Clears every checked value of <paramref name="component"/> that <paramref name="documentText"/> never states; returns the names of the dropped fields.</summary>
    public static IReadOnlyList<string> DropUnstated(JsonObject component, string documentText)
    {
        var stated = Number().Matches(PageMarker().Replace(documentText, "")).Select(m => Parse(m.Value)).ToHashSet();
        var dropped = new List<string>();

        foreach (var field in NumberFields)
        {
            if (component[field] is JsonValue value && value.TryGetValue<double>(out var number) && !stated.Contains(Round(number)))
            {
                component[field] = null;
                dropped.Add(field);
            }
        }

        if (component["becOutputs"] is JsonArray rails)
        {
            foreach (var rail in rails.OfType<JsonObject>().ToList())
            {
                var voltage = rail["voltage"]?.GetValue<double>();
                var current = rail["maxCurrentA"]?.GetValue<double>();
                if (voltage is null || current is null || !stated.Contains(Round(voltage.Value)) || !stated.Contains(Round(current.Value)))
                {
                    rails.Remove(rail);
                    dropped.Add("becOutputs");
                }
            }
        }
        return dropped.Distinct().ToList();
    }

    private static double Round(double value) => Math.Round(value, 3);

    private static double Parse(string number) =>
        Round(double.Parse(number.Replace(',', '.'), CultureInfo.InvariantCulture));

    [GeneratedRegex(@"(?<![\w.,])\d+(?:[.,]\d+)?")]
    private static partial Regex Number();

    /// <summary>The "--- page N ---" separators the reader puts between pages; their numbers are not part of the document.</summary>
    [GeneratedRegex(@"^--- page \d+ ---$", RegexOptions.Multiline)]
    private static partial Regex PageMarker();
}
