using System.Text.RegularExpressions;
using WingBuildHandbook.Domain.Catalog;

namespace WingBuildHandbook.Domain.Compatibility;

// Rules that only apply once the platform is known: what a flying wing or a plane asks of a stack even before its servos, receiver and GPS are listed.
public static partial class CompatibilityChecker
{
    /// <summary>What a fixed-wing build asks of a stack on its own, without the servos, receiver or GPS in the parts list.</summary>
    private static IEnumerable<CompatibilityIssue> PlatformRules(IReadOnlyList<PartQty> parts, Platform platform)
    {
        var label = platform == Platform.FlyingWing ? "flying wing" : "plane";
        var servos = Math.Max(MinServos(platform), parts.Where(p => p.Component.Type == ComponentType.Servo).Sum(p => p.Qty));
        var fc = parts.FirstOfType(ComponentType.FlightController);
        if (fc is not null)
        {
            yield return PlatformOutputs(fc, servos, label);
            yield return PlatformUarts(fc, label);
            yield return PlatformFirmware(fc);
        }
        if (PlatformServoBec(parts, servos) is { } bec) yield return bec;
        var esc = parts.FirstOfType(ComponentType.Esc);
        var motor = parts.FirstOfType(ComponentType.Motor);
        if (esc is not null && PlatformEsc(esc, motor, label) is { } escIssue) yield return escIssue;
    }

    private static CompatibilityIssue PlatformOutputs(Component fc, int servos, string label)
    {
        const string rule = "platform.outputs";
        var needed = servos + 1;
        if (fc.ServoOutputs is not { } servoOutputs || fc.MotorOutputs is not { } motorOutputs)
        {
            // One undocumented count makes any verdict a guess: say which field to fill in.
            List<MissingField> missing = [];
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

    private static readonly string[] FirmwareNames = ["iNav", "ArduPilot", "ArduPlane"];

    /// <summary>Name, features and notes in one string, for rules that look for a word the catalog has no field for.</summary>
    private static string SearchText(Component component) => string.Join(" ", component.Features.Append(component.Notes ?? "").Append(component.Name));

    private static CompatibilityIssue PlatformFirmware(Component fc)
    {
        const string rule = "platform.firmware";
        var text = SearchText(fc);
        var firmware = FirmwareNames.Where(f => text.Contains(f, StringComparison.OrdinalIgnoreCase)).ToList();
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
        if (FourInOne().IsMatch(SearchText(esc)))
            return new(Severity.Warn, rule,
                $"{esc.Name} is a 4-in-1 ESC: a single-motor {label} uses one channel and three stay idle. It works, but a single ESC is lighter", [esc.Id]);
        return null;
    }

    [GeneratedRegex(@"4\s*-?\s*in\s*-?\s*1", RegexOptions.IgnoreCase)]
    private static partial Regex FourInOne();
}
