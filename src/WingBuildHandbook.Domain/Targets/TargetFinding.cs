using WingBuildHandbook.Domain.Compatibility;

namespace WingBuildHandbook.Domain.Targets;

/// <summary>Match: both sides state the same. Mismatch: they differ. Unknown: the catalog lacks a field, or the target lacks a value (say, no
/// <c>MAX_PWM_OUTPUT_PORTS</c>; then <c>MissingFields</c> is null on purpose), so no verdict.</summary>
public enum TargetVerdict { Match, Mismatch, Unknown }

/// <param name="Check">Stable check id, e.g. <c>uart.pads</c>.</param>
/// <param name="MissingFields">For an Unknown verdict, the catalog fields to fill in to get one; null for the others.</param>
public sealed record TargetFinding(string Check, TargetVerdict Verdict, string Detail, IReadOnlyList<MissingField>? MissingFields = null);
