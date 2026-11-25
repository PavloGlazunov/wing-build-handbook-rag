using FpvBuildAdvisor.Core.Catalog;

namespace FpvBuildAdvisor.Core.Compatibility;

public enum Severity { Ok, Warn, Fail, Unknown }

/// <summary>A component and how many of it the build uses (e.g. 4 servos).</summary>
public sealed record PartQty(Component Component, int Qty);

/// <param name="Rule">Stable rule id, e.g. <c>uart.count</c>.</param>
/// <param name="ComponentIds">Components the verdict is about.</param>
public sealed record CompatibilityIssue(Severity Severity, string Rule, string Message, IReadOnlyList<string> ComponentIds);
