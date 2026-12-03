using System.Text.Json.Serialization;
using WingBuildHandbook.Domain.Catalog;

namespace WingBuildHandbook.Domain.Compatibility;

public enum Severity { Ok, Warn, Fail, Unknown }

/// <summary>The kind of aircraft the parts are for; anything but <see cref="Unspecified"/> adds the platform.* rules.</summary>
public enum Platform { Unspecified, FlyingWing, Plane }

/// <summary>A component and how many of it the build uses (e.g. 4 servos).</summary>
public sealed record PartQty(Component Component, int Qty);

/// <summary>A catalog field that is empty and keeps a rule from giving a verdict: the JSON name of the field in <c>data/catalog/&lt;ComponentId&gt;.json</c>.</summary>
public sealed record MissingField(string ComponentId, string Field);

/// <param name="Rule">Stable rule id, e.g. <c>uart.count</c>.</param>
/// <param name="ComponentIds">Components the verdict is about.</param>
/// <param name="MissingFields">For an Unknown verdict, the catalog fields to fill in to get one; absent for the other severities.</param>
public sealed record CompatibilityIssue(
    Severity Severity, string Rule, string Message, IReadOnlyList<string> ComponentIds,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<MissingField>? MissingFields = null);
