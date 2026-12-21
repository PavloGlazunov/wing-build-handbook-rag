using WingBuildHandbook.Domain.Catalog;

namespace WingBuildHandbook.Domain.Compatibility;

/// <summary>
/// Deterministic compatibility rules over catalog data. Each rule emits exactly one issue when its
/// participants are present, nothing otherwise. A missing (null) field yields <see cref="Severity.Unknown"/>,
/// never <see cref="Severity.Fail"/>.
/// </summary>
public static partial class CompatibilityChecker
{
    /// <summary>Servos a platform needs at least: two elevons on a flying wing; aileron(s), elevator and rudder on a plane (ailerons on a Y-cable).</summary>
    public static int MinServos(Platform platform) => platform == Platform.FlyingWing ? 2 : 3;

    /// <summary>Peak current assumed per servo when sizing the servo BEC; a stalled 9 g servo draws about this much.</summary>
    public const double ServoPeakCurrentA = 0.75;

    public static IReadOnlyList<CompatibilityIssue> Check(IReadOnlyList<PartQty> parts, Platform platform = Platform.Unspecified)
    {
        var issues = CheckParts(parts);
        if (platform != Platform.Unspecified) issues.AddRange(PlatformRules(parts, platform));
        return issues;
    }

    private static List<CompatibilityIssue> CheckParts(IReadOnlyList<PartQty> parts)
    {
        List<CompatibilityIssue> issues = [];
        var fc = parts.FirstOfType(ComponentType.FlightController);
        var battery = parts.FirstOfType(ComponentType.Battery);
        var airframe = parts.FirstOfType(ComponentType.Airframe);

        issues.AddRange(BatteryDirect(parts, battery));
        issues.AddRange(BecRails(parts));
        if (fc is not null)
        {
            issues.AddRange(UartCount(parts, fc));
            issues.AddRange(SharedProtocol(parts, fc, ComponentType.Receiver, "protocol.rx-fc"));
            issues.AddRange(SharedProtocol(parts, fc, ComponentType.Gps, "protocol.gps-fc"));
            issues.AddRange(SharedProtocol(parts, fc, ComponentType.Esc, "protocol.esc-fc"));
            issues.AddRange(Outputs(parts, fc, ComponentType.Servo, fc.ServoOutputs, "outputs.servo", "servo"));
            issues.AddRange(Outputs(parts, fc, ComponentType.Motor, fc.MotorOutputs, "outputs.motor", "motor"));
        }
        issues.AddRange(VideoSystemMatch(parts));
        if (airframe is not null) issues.AddRange(Mtow(parts, airframe));
        return issues;
    }

    private static IEnumerable<CompatibilityIssue> BatteryDirect(IReadOnlyList<PartQty> parts, Component? battery)
    {
        var consumers = parts.Select(p => p.Component)
            .Where(c => c.PowerInput == PowerInput.BatteryDirect && c.Type != ComponentType.Battery).ToList();
        if (battery is null || consumers.Count == 0) yield break;

        const string rule = "power.battery-direct";
        if (battery.CellsMin is not { } cells)
        {
            yield return new(Severity.Unknown, rule, $"{battery.Name}: cell count unknown", [battery.Id], [new(battery.Id, "cellsMin")]);
            yield break;
        }

        var failed = consumers.Where(c => c.CellsMin is { } min && c.CellsMax is { } max && (cells < min || cells > max)).ToList();
        var unknown = consumers.Where(c => c.CellsMin is null || c.CellsMax is null).ToList();
        if (failed.Count > 0)
            yield return new(Severity.Fail, rule,
                string.Join("; ", failed.Select(c => $"{c.Name} accepts {c.CellsMin}–{c.CellsMax}S but the battery is {cells}S")),
                failed.Select(c => c.Id).ToList());
        else if (unknown.Count > 0)
            yield return new(Severity.Unknown, rule,
                $"Cell range unknown for: {string.Join(", ", unknown.Select(c => c.Name))}", unknown.Select(c => c.Id).ToList(),
                unknown.SelectMany(c => Missing(c, (c.CellsMin is null, "cellsMin"), (c.CellsMax is null, "cellsMax"))).ToList());
        else
            yield return new(Severity.Ok, rule, $"All battery-powered parts accept {cells}S", consumers.Select(c => c.Id).ToList());
    }

    private static IEnumerable<CompatibilityIssue> BecRails(IReadOnlyList<PartQty> parts)
    {
        var consumers = parts.Select(p => (Part: p, Volts: p.Component.PowerInput.BecVolts())).Where(c => c.Volts is not null).ToList();
        if (consumers.Count == 0) yield break;

        const string rule = "power.bec";
        var rails = parts.SelectMany(p => p.Component.BecOutputs.Select(b => (p.Component, Bec: b))).ToList();
        var worst = Severity.Ok;
        List<string> messages = [];
        List<string> ids = [];
        List<MissingField> missing = [];

        foreach (var group in consumers.GroupBy(c => c.Volts.GetValueOrDefault(), c => c.Part))
        {
            var check = CheckRail(group.Key, group.ToList(), rails);
            worst = Worst(worst, check.Severity);
            messages.Add(check.Message);
            ids.AddRange(group.Select(p => p.Component.Id));
            missing.AddRange(check.Missing);
        }

        yield return new(worst, rule, string.Join("; ", messages), ids.Distinct().ToList(), worst == Severity.Unknown && missing.Count > 0 ? missing.Distinct().ToList() : null);
    }

    private sealed record RailCheck(Severity Severity, string Message, IReadOnlyList<MissingField> Missing);

    /// <summary>One voltage: do the BEC rails of that voltage cover what the parts on it draw?</summary>
    private static RailCheck CheckRail(double voltage, List<PartQty> consumers, List<(Component Component, BecOutput Bec)> rails)
    {
        var supply = rails.Where(r => Math.Abs(r.Bec.Voltage - voltage) < 0.5).ToList();
        var names = Names(consumers);
        if (supply.Count == 0)
            return new RailCheck(Severity.Fail, $"{names} need a {Volts(voltage)} V BEC but no part provides one", []);

        var unknownDraw = consumers.Where(p => p.Component.CurrentDrawA is null).ToList();
        if (unknownDraw.Count > 0)
            return new RailCheck(Severity.Unknown, $"{Volts(voltage)} V rail: current draw unknown for {string.Join(", ", unknownDraw.Select(p => p.Component.Name))}",
                unknownDraw.Select(p => new MissingField(p.Component.Id, "currentDrawA")).ToList());

        var draw = consumers.Sum(p => p.Component.CurrentDrawA.GetValueOrDefault() * p.Qty);
        var largestRail = supply.Max(r => r.Bec.MaxCurrentA);
        var combined = supply.Sum(r => r.Bec.MaxCurrentA);
        if (draw > combined)
            return new RailCheck(Severity.Fail, $"{Volts(voltage)} V: {names} draw {Amps(draw)} A but all {Volts(voltage)} V BECs together supply {Amps(combined)} A", []);
        if (draw > largestRail)
            // Separate rails are not one supply: the load must be split across them deliberately.
            return new RailCheck(Severity.Warn,
                $"{Volts(voltage)} V: {names} draw {Amps(draw)} A; the largest single BEC ({string.Join("/", supply.Select(r => r.Component.Name).Distinct())}) supplies {Amps(largestRail)} A, so the load must be split across rails", []);
        return new RailCheck(Severity.Ok, $"{Volts(voltage)} V rail: {Amps(draw)} A of {Amps(largestRail)} A used", []);
    }

    private static IEnumerable<CompatibilityIssue> UartCount(IReadOnlyList<PartQty> parts, Component fc)
    {
        var peripherals = parts.Where(p => p.Component.NeedsUart && p.Component.Id != fc.Id).ToList();
        if (peripherals.Count == 0) yield break;

        const string rule = "uart.count";
        var needed = peripherals.Sum(p => p.Qty);
        var ids = peripherals.Select(p => p.Component.Id).Prepend(fc.Id).ToList();
        if (fc.UartCount is not { } uarts)
            yield return new(Severity.Unknown, rule, $"{fc.Name}: UART count unknown; {needed} UART peripheral(s) requested", ids, [new(fc.Id, "uartCount")]);
        else if (needed > uarts)
            yield return new(Severity.Fail, rule, $"{needed} UART peripherals ({Names(peripherals)}) but {fc.Name} has {uarts} UARTs", ids);
        else
            yield return new(Severity.Ok, rule, $"{needed} of {uarts} UARTs used ({Names(peripherals)})", ids);
    }

    private static IEnumerable<CompatibilityIssue> SharedProtocol(IReadOnlyList<PartQty> parts, Component fc, ComponentType type, string rule)
    {
        var other = parts.FirstOrDefault(p => p.Component.Type == type)?.Component;
        if (other is null) yield break;

        var ids = new[] { fc.Id, other.Id };
        if (fc.Protocols.Count == 0 || other.Protocols.Count == 0)
        {
            yield return new(Severity.Unknown, rule, $"Protocols unknown for {(other.Protocols.Count == 0 ? other.Name : fc.Name)}", ids,
                new[] { other, fc }.Where(c => c.Protocols.Count == 0).Select(c => new MissingField(c.Id, "protocols")).ToList());
            yield break;
        }

        var shared = other.Protocols.Where(fc.HasProtocol).ToList();
        yield return shared.Count > 0
            ? new(Severity.Ok, rule, $"{other.Name} ↔ {fc.Name} via {string.Join("/", shared)}", ids)
            : new(Severity.Fail, rule, $"{other.Name} speaks {string.Join("/", other.Protocols)} but {fc.Name} supports {string.Join("/", fc.Protocols)}", ids);
    }

    private static IEnumerable<CompatibilityIssue> Outputs(IReadOnlyList<PartQty> parts, Component fc, ComponentType type, int? available, string rule, string label)
    {
        var needed = parts.Where(p => p.Component.Type == type).Sum(p => p.Qty);
        if (needed == 0) yield break;

        var ids = parts.Where(p => p.Component.Type == type).Select(p => p.Component.Id).Prepend(fc.Id).ToList();
        if (available is not { } outputs)
            yield return new(Severity.Unknown, rule, $"{fc.Name}: {label} output count unknown; {needed} needed", ids, [new(fc.Id, $"{label}Outputs")]);
        else if (needed > outputs)
            yield return new(Severity.Fail, rule, $"{needed} {label} outputs needed but {fc.Name} has {outputs}", ids);
        else
            yield return new(Severity.Ok, rule, $"{needed} of {outputs} {label} outputs used", ids);
    }

    private static IEnumerable<CompatibilityIssue> VideoSystemMatch(IReadOnlyList<PartQty> parts)
    {
        var camera = parts.FirstOfType(ComponentType.Camera);
        var vtx = parts.FirstOfType(ComponentType.Vtx);
        if (camera is null || vtx is null) yield break;

        const string rule = "video.system";
        var ids = new[] { camera.Id, vtx.Id };
        if (camera.VideoSystem == VideoSystem.None || vtx.VideoSystem == VideoSystem.None)
            yield return new(Severity.Unknown, rule, "Video system not specified for camera or VTX", ids,
                new[] { camera, vtx }.Where(c => c.VideoSystem == VideoSystem.None).Select(c => new MissingField(c.Id, "videoSystem")).ToList());
        else if (camera.VideoSystem == vtx.VideoSystem)
            yield return new(Severity.Ok, rule, $"Camera and VTX are both {camera.VideoSystem}", ids);
        else
            yield return new(Severity.Fail, rule, $"{camera.Name} is {camera.VideoSystem} but {vtx.Name} is {vtx.VideoSystem}", ids);
    }

    private static IEnumerable<CompatibilityIssue> Mtow(IReadOnlyList<PartQty> parts, Component airframe)
    {
        const string rule = "weight.mtow";
        var ids = parts.Select(p => p.Component.Id).ToList();
        if (airframe.MaxTakeoffWeightG is not { } mtow)
        {
            yield return new(Severity.Unknown, rule, $"{airframe.Name}: maximum take-off weight unknown", [airframe.Id], [new(airframe.Id, "maxTakeoffWeightG")]);
            yield break;
        }

        var unknown = parts.Where(p => p.Component.WeightGrams is null).Select(p => p.Component.Name).ToList();
        if (unknown.Count > 0)
        {
            yield return new(Severity.Unknown, rule, $"Weight unknown for: {string.Join(", ", unknown)}", ids,
                parts.Where(p => p.Component.WeightGrams is null).Select(p => new MissingField(p.Component.Id, "weightGrams")).Distinct().ToList());
            yield break;
        }

        var total = parts.Sum(p => p.Component.WeightGrams!.Value * p.Qty);
        yield return total > mtow
            ? new(Severity.Fail, rule, $"Total {total.ToInvariant("0")} g exceeds the {mtow.ToInvariant("0")} g MTOW of {airframe.Name}", ids)
            : new(Severity.Ok, rule, $"Total {total.ToInvariant("0")} g within the {mtow.ToInvariant("0")} g MTOW ({(mtow - total).ToInvariant("0")} g margin)", ids);
    }

    /// <summary>The fields among the given pairs (is it empty, JSON name) that are empty, as missing fields of <paramref name="component"/>.</summary>
    private static IEnumerable<MissingField> Missing(Component component, params (bool IsEmpty, string Field)[] fields) =>
        fields.Where(f => f.IsEmpty).Select(f => new MissingField(component.Id, f.Field));

    private static Severity Worst(Severity a, Severity b) => Rank(a) >= Rank(b) ? a : b;

    /// <summary>A rule that cannot tell (Unknown) outranks a warning but not a failure.</summary>
    private static int Rank(Severity severity) => severity switch
    {
        Severity.Ok => 0,
        Severity.Warn => 1,
        Severity.Unknown => 2,
        Severity.Fail => 3,
        _ => throw new ArgumentOutOfRangeException(nameof(severity), severity, null),
    };

    private static string Amps(double a) => a.ToInvariant("0.##");

    private static string Volts(double v) => v.ToInvariant("0.#");

    private static string Names(IEnumerable<PartQty> parts) =>
        string.Join(", ", parts.Select(p => p.Qty > 1 ? $"{p.Qty}× {p.Component.Name}" : p.Component.Name));
}
