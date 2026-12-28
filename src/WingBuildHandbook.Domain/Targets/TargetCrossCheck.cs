using System.Globalization;
using System.Text.RegularExpressions;
using WingBuildHandbook.Domain.Catalog;
using WingBuildHandbook.Domain.Compatibility;

namespace WingBuildHandbook.Domain.Targets;

/// <summary>
/// Compares what a catalog component says about its UARTs, I2C buses and PWM outputs with an iNav target. A null catalog
/// field is Unknown, never a mismatch. When the target uses <c>#if</c>, its sets are a union over branches.
/// </summary>
public static partial class TargetCrossCheck
{
    public static IReadOnlyList<TargetFinding> Run(Component component, TargetDefinition target) =>
    [
        UartCount(component, target),
        UartPads(component, target),
        I2cBuses(component, target),
        PwmTimers(component, target),
        PwmCount(component, target),
    ];

    private static TargetFinding UartCount(Component component, TargetDefinition target)
    {
        const string check = "uart.count";
        if (component.UartCount is not { } count) return Unknown(check, component, "uartCount", "Catalog has no UART count.");

        return count == target.Uarts.Count
            ? new(check, TargetVerdict.Match, Inv($"Catalog and target both have {count} UARTs."))
            : new(check, TargetVerdict.Mismatch, Inv($"Catalog has {count} UARTs, target defines {target.Uarts.Count}."));
    }

    private static TargetFinding UartPads(Component component, TargetDefinition target)
    {
        const string check = "uart.pads";
        if (component.Pinout is not { } pinout) return Unknown(check, component, "pinout", "Catalog has no pinout.");

        var fromPads = GroupNumbers(pinout.Pads.Select(p => p.Group), UartGroupRegex());
        var onlyPinout = fromPads.Except(target.Uarts).Order().ToList();
        var onlyTarget = target.Uarts.Except(fromPads).Order().ToList();
        if (onlyPinout.Count == 0 && onlyTarget.Count == 0)
            return new(check, TargetVerdict.Match, Inv($"Pad groups and target both have {Names("UART", fromPads)}."));

        return new(check, TargetVerdict.Mismatch, Differences("UART", onlyPinout, onlyTarget));
    }

    private static TargetFinding I2cBuses(Component component, TargetDefinition target)
    {
        const string check = "i2c.buses";
        if (component.Pinout is not { } pinout) return Unknown(check, component, "pinout", "Catalog has no pinout.");

        var groups = pinout.Pads.Where(p => p.Function is PinFunction.I2cSda or PinFunction.I2cScl).Select(p => p.Group).ToList();
        if (groups.Any(g => !I2cGroupRegex().IsMatch(g)))
            return Unknown(check, component, "pinout", "An I2C pad group does not name its bus (expected I2C1, I2C2, ...).");

        var fromPads = GroupNumbers(groups, I2cGroupRegex());
        var onlyPinout = fromPads.Except(target.I2cBuses).Order().ToList();
        var onlyTarget = target.I2cBuses.Except(fromPads).Order().ToList();
        if (onlyPinout.Count == 0 && onlyTarget.Count == 0)
            return new(check, TargetVerdict.Match, fromPads.Count == 0 ? "Neither pad groups nor target have an I2C bus." : Inv($"Pad groups and target both have {Names("I2C", fromPads)}."));

        return new(check, TargetVerdict.Mismatch, Differences("I2C", onlyPinout, onlyTarget));
    }

    private static TargetFinding PwmTimers(Component component, TargetDefinition target)
    {
        const string check = "pwm.timers";
        if (component.Pinout is not { } pinout) return Unknown(check, component, "pinout", "Catalog has no pinout.");

        List<(string Label, string Timer, string Channel)> pads = [];
        foreach (var pad in pinout.Pads)
        {
            if (pad.Function != PinFunction.Pwm || !OutputLabelRegex().IsMatch(pad.Label)) continue;
            if (TimerNoteRegex().Match(pad.Note) is { Success: true } m) pads.Add((pad.Label, m.Groups[1].Value, m.Groups[2].Value));
        }
        if (pads.Count == 0)
            return Unknown(check, component, "pinout", "No S<n> PWM pad names its timer and channel in its note, e.g. TIM8_CH4.");

        List<string> problems = [];
        foreach (var (label, timer, channel) in pads.OrderBy(p => LabelNumber(p.Label)))
        {
            var outputs = target.Timers.Where(t => t.Label == label).ToList();
            if (outputs.Count == 0) problems.Add($"{label} is {timer}_{channel} in the catalog, the target has no output {label}");
            else if (!outputs.Any(t => t.Timer == timer && t.Channel == channel))
                problems.Add($"{label} is {timer}_{channel} in the catalog, {string.Join(" / ", outputs.Select(t => $"{t.Timer}_{t.Channel}"))} in the target");
        }
        // A pad without a timer note is missing catalog info, not a disagreement: only an output with no S<n> pad at all is reported.
        var padLabels = pinout.Pads.Where(p => p.Function == PinFunction.Pwm && OutputLabelRegex().IsMatch(p.Label)).Select(p => p.Label).ToHashSet();
        foreach (var label in target.Timers.Select(t => t.Label).OfType<string>().Where(l => OutputLabelRegex().IsMatch(l) && !padLabels.Contains(l)).Distinct().OrderBy(LabelNumber))
            problems.Add($"{label} is in the target but has no PWM pad in the catalog");

        return problems.Count == 0
            ? new(check, TargetVerdict.Match, Inv($"All {pads.Count} labelled PWM pads use the timer and channel the target assigns."))
            : new(check, TargetVerdict.Mismatch, string.Join("; ", problems) + ".");
    }

    /// <summary>Counts the S-labelled pads of the catalog and the S-labelled outputs of the target. <c>servoOutputs</c> and <c>MAX_PWM_OUTPUT_PORTS</c> are quoted for information only: the catalog may count a pad (say, the LED pad as PWM12) that iNav does not drive.</summary>
    private static TargetFinding PwmCount(Component component, TargetDefinition target)
    {
        const string check = "pwm.count";
        if (component.Pinout is not { } pinout) return Unknown(check, component, "pinout", "Catalog has no pinout.");

        var padCount = pinout.Pads.Where(p => p.Function == PinFunction.Pwm && OutputLabelRegex().IsMatch(p.Label)).Select(p => p.Label).Distinct().Count();
        var outputCount = target.Timers.Select(t => t.Label).OfType<string>().Where(l => OutputLabelRegex().IsMatch(l)).Distinct().Count();
        if (padCount == 0) return Unknown(check, component, "pinout", "The catalog pinout has no S<n> PWM pad.");
        if (outputCount == 0) return new(check, TargetVerdict.Unknown, "The target has no S<n>-labelled timer output.");

        var counts = Inv($"Catalog has {padCount} S pads, target has {outputCount} S outputs.");
        var info = Inv($" Info only: {(component.ServoOutputs is { } servos ? $"catalog servoOutputs {servos}" : "catalog servoOutputs not stated")}, {(target.MaxPwmOutputPorts is { } max ? $"iNav MAX_PWM_OUTPUT_PORTS {max}" : "iNav MAX_PWM_OUTPUT_PORTS not stated")}; the catalog may count outputs iNav does not drive.");
        return new(check, padCount == outputCount ? TargetVerdict.Match : TargetVerdict.Mismatch, counts + info);
    }

    private static TargetFinding Unknown(string check, Component component, string field, string detail) =>
        new(check, TargetVerdict.Unknown, detail, [new MissingField(component.Id, field)]);

    private static HashSet<int> GroupNumbers(IEnumerable<string> groups, Regex pattern) =>
        [.. groups.Select(g => pattern.Match(g)).Where(m => m.Success).Select(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture))];

    private static string Names(string prefix, IEnumerable<int> numbers) => string.Join(", ", numbers.Order().Select(n => prefix + n.ToString(CultureInfo.InvariantCulture)));

    private static string Differences(string prefix, List<int> onlyPinout, List<int> onlyTarget)
    {
        List<string> parts = [];
        if (onlyPinout.Count > 0) parts.Add($"only in the catalog pinout: {Names(prefix, onlyPinout)}");
        if (onlyTarget.Count > 0) parts.Add($"only in the target: {Names(prefix, onlyTarget)}");
        return string.Join("; ", parts) + ".";
    }

    private static int LabelNumber(string label) => int.Parse(label.AsSpan(1), CultureInfo.InvariantCulture);

    private static string Inv(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    [GeneratedRegex(@"^UART(\d+)$", RegexOptions.IgnoreCase)]
    private static partial Regex UartGroupRegex();

    [GeneratedRegex(@"^I2C(\d+)$", RegexOptions.IgnoreCase)]
    private static partial Regex I2cGroupRegex();

    [GeneratedRegex(@"^S\d+$")]
    private static partial Regex OutputLabelRegex();

    [GeneratedRegex(@"(TIM\d+)_(CH\d+N?)")]
    private static partial Regex TimerNoteRegex();
}
