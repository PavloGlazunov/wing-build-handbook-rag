using System.Globalization;
using System.Text.RegularExpressions;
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
        var issues = CheckParts(parts).ToList();
        if (platform != Platform.Unspecified) issues.AddRange(PlatformRules(parts, platform));
        return issues;
    }

    private static List<CompatibilityIssue> CheckParts(IReadOnlyList<PartQty> parts)
    {
        var issues = new List<CompatibilityIssue>();
        var fc = parts.FirstOrDefault(p => p.Component.Type == ComponentType.FlightController)?.Component;
        var battery = parts.FirstOrDefault(p => p.Component.Type == ComponentType.Battery)?.Component;
        var airframe = parts.FirstOrDefault(p => p.Component.Type == ComponentType.Airframe)?.Component;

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

    /// <summary>What a fixed-wing build asks of a stack on its own, without the servos, receiver or GPS in the parts list.</summary>
    private static IEnumerable<CompatibilityIssue> PlatformRules(IReadOnlyList<PartQty> parts, Platform platform)
    {
        var label = platform == Platform.FlyingWing ? "flying wing" : "plane";
        var servos = Math.Max(MinServos(platform), parts.Where(p => p.Component.Type == ComponentType.Servo).Sum(p => p.Qty));
        var fc = parts.FirstOrDefault(p => p.Component.Type == ComponentType.FlightController)?.Component;
        if (fc is not null)
        {
            yield return PlatformOutputs(fc, servos, label);
            yield return PlatformUarts(fc, label);
            yield return PlatformFirmware(fc);
        }
        if (PlatformServoBec(parts, servos) is { } bec) yield return bec;
        var esc = parts.FirstOrDefault(p => p.Component.Type == ComponentType.Esc)?.Component;
        var motor = parts.FirstOrDefault(p => p.Component.Type == ComponentType.Motor)?.Component;
        if (esc is not null && PlatformEsc(esc, motor, label) is { } escIssue) yield return escIssue;
    }

    private static CompatibilityIssue PlatformOutputs(Component fc, int servos, string label)
    {
        const string rule = "platform.outputs";
        var needed = servos + 1;
        if (fc.ServoOutputs is not { } servoOutputs || fc.MotorOutputs is not { } motorOutputs)
        {
            // One undocumented count makes any verdict a guess: say which field to fill in.
            var missing = new List<MissingField>();
            if (fc.ServoOutputs is null) missing.Add(new(fc.Id, "servoOutputs"));
            if (fc.MotorOutputs is null) missing.Add(new(fc.Id, "motorOutputs"));
            return new(Severity.Unknown, rule,
                $"{fc.Name}: {string.Join(" and ", missing.Select(m => m.Field))} not stated; a {label} needs 1 motor and {servos} servo outputs", [fc.Id], missing);
        }

        var total = servoOutputs + motorOutputs;
        if (total < needed)
            return new(Severity.Fail, rule, $"A {label} needs {needed} outputs (1 motor + {servos} servos) but {fc.Name} has {total}", [fc.Id]);
        if (servoOutputs >= servos)
            return new(Severity.Ok, rule, $"{fc.Name}: {servoOutputs} servo outputs for the {servos} servos of a {label}", [fc.Id]);
        return new(Severity.Warn, rule,
            $"{fc.Name} lists {servoOutputs} servo outputs; the {servos} servos of a {label} must run on motor outputs, which iNav and " +
            "ArduPlane can reassign only where the firmware target's timer groups allow it: check the target before buying", [fc.Id]);
    }

    private static CompatibilityIssue PlatformUarts(Component fc, string label)
    {
        const string rule = "platform.uarts";
        return fc.UartCount switch
        {
            null => new(Severity.Unknown, rule, $"{fc.Name}: UART count unknown; a {label} with navigation needs 2 (receiver and GPS)", [fc.Id], [new(fc.Id, "uartCount")]),
            < 2 => new(Severity.Fail, rule, $"{fc.Name} has {fc.UartCount} UART; a {label} with navigation needs 2 (receiver and GPS)", [fc.Id]),
            var uarts => new(Severity.Ok, rule, $"{fc.Name}: {uarts} UARTs, enough for a receiver and GPS", [fc.Id]),
        };
    }

    private static CompatibilityIssue PlatformFirmware(Component fc)
    {
        const string rule = "platform.firmware";
        var text = string.Join(" ", fc.Features.Append(fc.Notes ?? "").Append(fc.Name));
        var firmware = new[] { "iNav", "ArduPilot", "ArduPlane" }.Where(f => text.Contains(f, StringComparison.OrdinalIgnoreCase)).ToList();
        return firmware.Count > 0
            ? new(Severity.Ok, rule, $"{fc.Name}: {string.Join("/", firmware)} support stated", [fc.Id])
            : new(Severity.Unknown, rule, $"{fc.Name}: iNav / ArduPilot support not stated; check that a firmware target exists for this board", [fc.Id], [new(fc.Id, "features")]);
    }

    /// <summary>Servo supply when no servos are listed (listed ones are checked by power.bec against their own draw).</summary>
    private static CompatibilityIssue? PlatformServoBec(IReadOnlyList<PartQty> parts, int servos)
    {
        if (parts.Any(p => p.Component.Type == ComponentType.Servo)) return null;
        var boards = parts.Select(p => p.Component).Where(c => c.Type is ComponentType.FlightController or ComponentType.Esc).ToList();
        if (boards.Count == 0) return null;

        const string rule = "platform.servo-bec";
        var need = servos * ServoPeakCurrentA;
        // Any part can supply the servos (a separate BEC or PDB board), the same as in power.bec; the FC and ESC are only the fallback owners of the missing field.
        var rails = parts.SelectMany(p => p.Component.BecOutputs.Select(b => (Board: p.Component, Bec: b))).ToList();
        var ids = boards.Select(c => c.Id).Concat(rails.Select(r => r.Board.Id)).Distinct().ToList();
        if (rails.Count == 0)
            return new(Severity.Unknown, rule, $"No BEC rails listed for {string.Join(", ", boards.Select(c => c.Name))}; {servos} servos need a 5–8.4 V rail of about {Amps(need)} A",
                ids, boards.Select(c => new MissingField(c.Id, "becOutputs")).ToList());

        var servoRails = rails.Where(r => r.Bec.Voltage is >= 4.5 and <= 8.4).ToList();
        if (servoRails.Count == 0)
            return new(Severity.Fail, rule, $"No 5–8.4 V rail for servos (rails: {string.Join(", ", rails.Select(r => $"{Volts(r.Bec.Voltage)} V"))}); add a servo BEC", ids);

        var best = servoRails.MaxBy(r => r.Bec.MaxCurrentA);
        return best.Bec.MaxCurrentA >= need
            ? new(Severity.Ok, rule, $"{best.Board.Name} {Volts(best.Bec.Voltage)} V BEC gives {Amps(best.Bec.MaxCurrentA)} A for {servos} servos (about {Amps(need)} A peak)", ids)
            : new(Severity.Warn, rule,
                $"Best servo rail is {best.Board.Name} {Volts(best.Bec.Voltage)} V {Amps(best.Bec.MaxCurrentA)} A, below the about {Amps(need)} A peak of {servos} servos " +
                $"({Amps(ServoPeakCurrentA)} A each assumed) and shared with the receiver and GPS; add a separate servo BEC", ids);
    }

    private static CompatibilityIssue? PlatformEsc(Component esc, Component? motor, string label)
    {
        const string rule = "platform.esc";
        if (motor is { MaxCurrentA: { } motorA } && esc.MaxCurrentA is { } escA)
            return escA < motorA
                ? new(Severity.Fail, rule, $"{esc.Name} is rated {Amps(escA)} A per motor but {motor.Name} draws up to {Amps(motorA)} A", [esc.Id, motor.Id])
                : new(Severity.Ok, rule, $"{esc.Name} {Amps(escA)} A covers {motor.Name} at {Amps(motorA)} A", [esc.Id, motor.Id]);
        if (FourInOne().IsMatch(string.Join(" ", esc.Features.Append(esc.Notes ?? "").Append(esc.Name))))
            return new(Severity.Warn, rule,
                $"{esc.Name} is a 4-in-1 ESC: a single-motor {label} uses one channel and three stay idle. It works, but a single ESC is lighter", [esc.Id]);
        return null;
    }

    [GeneratedRegex(@"4\s*-?\s*in\s*-?\s*1", RegexOptions.IgnoreCase)]
    private static partial Regex FourInOne();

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
                unknown.SelectMany(c => Missing(c, (c.CellsMin, "cellsMin"), (c.CellsMax, "cellsMax"))).ToList());
        else
            yield return new(Severity.Ok, rule, $"All battery-powered parts accept {cells}S", consumers.Select(c => c.Id).ToList());
    }

    private static IEnumerable<CompatibilityIssue> BecRails(IReadOnlyList<PartQty> parts)
    {
        var consumers = parts.Where(p => BecVoltage(p.Component.PowerInput) is not null).ToList();
        if (consumers.Count == 0) yield break;

        const string rule = "power.bec";
        var rails = parts.SelectMany(p => p.Component.BecOutputs.Select(b => (p.Component, Bec: b))).ToList();
        var worst = Severity.Ok;
        var messages = new List<string>();
        var ids = new List<string>();
        var missing = new List<MissingField>();

        foreach (var group in consumers.GroupBy(p => BecVoltage(p.Component.PowerInput)!.Value))
        {
            var voltage = group.Key;
            var supply = rails.Where(r => Math.Abs(r.Bec.Voltage - voltage) < 0.5).ToList();
            var names = string.Join(", ", group.Select(p => p.Qty > 1 ? $"{p.Qty}× {p.Component.Name}" : p.Component.Name));
            ids.AddRange(group.Select(p => p.Component.Id));

            if (supply.Count == 0)
            {
                worst = Severity.Fail;
                messages.Add($"{names} need a {Volts(voltage)} V BEC but no part provides one");
                continue;
            }

            if (group.Any(p => p.Component.CurrentDrawA is null))
            {
                worst = Worst(worst, Severity.Unknown);
                messages.Add($"{Volts(voltage)} V rail: current draw unknown for {string.Join(", ", group.Where(p => p.Component.CurrentDrawA is null).Select(p => p.Component.Name))}");
                missing.AddRange(group.Where(p => p.Component.CurrentDrawA is null).Select(p => new MissingField(p.Component.Id, "currentDrawA")));
                continue;
            }

            var draw = group.Sum(p => p.Component.CurrentDrawA!.Value * p.Qty);
            var largestRail = supply.Max(r => r.Bec.MaxCurrentA);
            var combined = supply.Sum(r => r.Bec.MaxCurrentA);
            if (draw > combined)
            {
                worst = Severity.Fail;
                messages.Add($"{Volts(voltage)} V: {names} draw {Amps(draw)} A but all {Volts(voltage)} V BECs together supply {Amps(combined)} A");
            }
            else if (draw > largestRail)
            {
                // Separate rails are not one supply: the load must be split across them deliberately.
                worst = Worst(worst, Severity.Warn);
                messages.Add($"{Volts(voltage)} V: {names} draw {Amps(draw)} A; the largest single BEC ({string.Join("/", supply.Select(r => r.Component.Name).Distinct())}) supplies {Amps(largestRail)} A, so the load must be split across rails");
            }
            else
            {
                messages.Add($"{Volts(voltage)} V rail: {Amps(draw)} A of {Amps(largestRail)} A used");
            }
        }

        yield return new(worst, rule, string.Join("; ", messages), ids.Distinct().ToList(), worst == Severity.Unknown && missing.Count > 0 ? missing.Distinct().ToList() : null);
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
        var camera = parts.FirstOrDefault(p => p.Component.Type == ComponentType.Camera)?.Component;
        var vtx = parts.FirstOrDefault(p => p.Component.Type == ComponentType.Vtx)?.Component;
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
            ? new(Severity.Fail, rule, $"Total {total:0} g exceeds the {mtow:0} g MTOW of {airframe.Name}", ids)
            : new(Severity.Ok, rule, $"Total {total:0} g within the {mtow:0} g MTOW ({mtow - total:0} g margin)", ids);
    }

    /// <summary>The fields among the given pairs (value, JSON name) that are empty, as missing fields of <paramref name="component"/>.</summary>
    private static IEnumerable<MissingField> Missing(Component component, params (object? Value, string Field)[] fields) =>
        fields.Where(f => f.Value is null).Select(f => new MissingField(component.Id, f.Field));

    private static double? BecVoltage(PowerInput input) => input switch
    {
        PowerInput.Bec5V => 5,
        PowerInput.Bec6V => 6,
        PowerInput.Bec9V => 9,
        PowerInput.Bec12V => 12,
        _ => null,
    };

    private static Severity Worst(Severity a, Severity b) => a == Severity.Fail || b == Severity.Fail ? Severity.Fail
        : a == Severity.Unknown || b == Severity.Unknown ? Severity.Unknown
        : a == Severity.Warn || b == Severity.Warn ? Severity.Warn : Severity.Ok;

    private static string Amps(double a) => a.ToString("0.##", CultureInfo.InvariantCulture);

    private static string Volts(double v) => v.ToString("0.#", CultureInfo.InvariantCulture);

    private static string Names(IEnumerable<PartQty> parts) =>
        string.Join(", ", parts.Select(p => p.Qty > 1 ? $"{p.Qty}× {p.Component.Name}" : p.Component.Name));
}
