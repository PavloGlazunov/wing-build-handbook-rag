using System.Globalization;
using System.Text.RegularExpressions;
using WingBuildHandbook.Domain.Catalog;
using WingBuildHandbook.Domain.Compatibility;

namespace WingBuildHandbook.Domain.Wiring;

/// <summary>
/// Deterministic wiring plan from catalog pinouts. UART peripherals take the flight controller's UART pad pairs in order
/// of UART number, receiver first and GPS second, except that a pair the pinout suggests for a kind of part (the UART that
/// firmware assigns to GPS by default) goes to that kind of part; a device's TX goes to the controller's RX pad and the other way round.
/// Power goes to a controller pad of the matching voltage, battery-powered parts to the battery or PDB. Any UART works in
/// iNav and ArduPlane once its function is set in the ports tab, so the UART choice is a suggestion, not a requirement.
/// Servo, ESC-signal and video wiring is not planned. I2C devices share the controller's first I2C pad pair.
/// </summary>
public static partial class WiringPlanner
{
    private const double VoltageTolerance = 0.5;
    private const string BatteryTarget = "Battery / PDB";

    private sealed record Device(string Label, Component Component);

    private sealed record UartPair(string Name, PinoutPad Tx, PinoutPad Rx, int? Number)
    {
        /// <summary>The kind of part the datasheet intends this UART for, from either pad; empty when it names none.</summary>
        public string SuggestedFor => !string.IsNullOrWhiteSpace(Tx.SuggestedFor) ? Tx.SuggestedFor : Rx.SuggestedFor;
    }

    private static readonly ComponentType[] WiredTypes =
        [ComponentType.Receiver, ComponentType.Gps, ComponentType.Vtx, ComponentType.Camera, ComponentType.Esc, ComponentType.Other];

    public static WiringPlan Plan(IReadOnlyList<PartQty> parts)
    {
        List<WireConnection> connections = [];
        List<string> warnings = [];
        List<UnassignedPeripheral> unassigned = [];

        var fc = parts.FirstOfType(ComponentType.FlightController);
        if (fc is null)
        {
            warnings.Add("No flight controller in the parts list: there is nothing to wire the parts to");
            return new WiringPlan(connections, warnings, unassigned);
        }

        var devices = Devices(parts);
        var fcPads = fc.Pinout?.Pads ?? [];
        if (fcPads.Count == 0)
        {
            warnings.Add($"{fc.Name} has no pinout in the catalog: its pad names are unknown, so no wiring can be planned");
            unassigned.AddRange(devices.Select(d => new UnassignedPeripheral(d.Label, $"{fc.Name} pinout unknown")));
            return new WiringPlan(connections, warnings, unassigned, fc.Name);
        }

        warnings.AddRange(PinoutWarnings(fc, devices));

        var pairs = UartPairs(fcPads);
        var uartDevices = devices.Where(d => d.Component.NeedsUart).ToList();
        if (uartDevices.Count > pairs.Count)
            warnings.Add($"{uartDevices.Count} UART peripherals but the {fc.Name} pinout lists only {pairs.Count} UART pad pairs");
        var pairByDevice = AssignUartPairs(fc, uartDevices, pairs, unassigned);

        var power = new PowerWiring(fc, fcPads);
        var fcSda = fcPads.FirstOrDefault(p => p.Function == PinFunction.I2cSda);
        var fcScl = fcPads.FirstOrDefault(p => p.Function == PinFunction.I2cScl);
        foreach (var device in devices)
        {
            if (pairByDevice.TryGetValue(device, out var pair)) AddUart(device, pair, connections, warnings);
            AddI2c(device, fcSda, fcScl, fc.Name, connections, warnings);
            power.Add(device, connections, warnings, unassigned);
        }
        power.WarnAboutSharedPads(warnings);

        var outOfScope = parts.Any(p => p.Component.Type is ComponentType.Servo or ComponentType.Motor or ComponentType.Esc or ComponentType.Camera
                                        || p.Component is { Type: ComponentType.Vtx, VideoSystem: not VideoSystem.None });
        if (outOfScope)
            warnings.Add("Servo, ESC-signal and video wiring (servo outputs, ESC signal, VID and camera pads) is not planned; see the flight controller's datasheet");

        return new WiringPlan(connections, warnings, unassigned, fc.Name);
    }

    private static List<string> PinoutWarnings(Component fc, List<Device> devices)
    {
        List<string> warnings = [];
        var unverified = devices.Select(d => d.Component).Prepend(fc)
            .Where(c => c.Pinout is { Verified: false }).Select(c => c.Name).Distinct().ToList();
        if (unverified.Count > 0)
            warnings.Add($"Pinouts not verified against the datasheets: {string.Join(", ", unverified)}. Compare the pads with the datasheet before soldering");
        var missing = devices.Where(d => d.Component.Pinout is null && (d.Component.NeedsUart || d.Component.PowerInput != PowerInput.None))
            .Select(d => d.Component.Name).Distinct().ToList();
        if (missing.Count > 0)
            warnings.Add($"No pinout in the catalog for: {string.Join(", ", missing)}. Their pad names are assumed; check them in the datasheet");
        return warnings;
    }

    private static Dictionary<Device, UartPair> AssignUartPairs(Component fc, List<Device> uartDevices, List<UartPair> pairs, List<UnassignedPeripheral> unassigned)
    {
        Dictionary<Device, UartPair> pairByDevice = [];
        var freePairs = pairs.ToList();
        var wantedTypes = uartDevices.Select(d => d.Component.Type.ToString()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var device in uartDevices)
        {
            // The pair suggested for this kind of part, else the lowest pair not reserved for a kind that is in the build, else the lowest.
            var pair = freePairs.FirstOrDefault(p => p.SuggestedFor.Equals(device.Component.Type.ToString(), StringComparison.OrdinalIgnoreCase))
                       ?? freePairs.FirstOrDefault(p => !wantedTypes.Contains(p.SuggestedFor))
                       ?? freePairs.FirstOrDefault();
            if (pair is null)
            {
                unassigned.Add(new UnassignedPeripheral(device.Label, $"no free UART on {fc.Name}"));
                continue;
            }
            freePairs.Remove(pair);
            pairByDevice[device] = pair;
        }
        return pairByDevice;
    }

    /// <summary>Power and ground of the BEC-powered parts: each takes a flight controller pad of its voltage, the devices of one voltage taking turns.</summary>
    private sealed class PowerWiring(Component fc, IReadOnlyList<PinoutPad> fcPads)
    {
        private readonly List<PinoutPad> _powerPads = fcPads.Where(p => p is { Function: PinFunction.Power, VoltageV: not null }).ToList();
        private readonly PinoutPad? _ground = fcPads.FirstOrDefault(p => p.Function == PinFunction.Ground);
        private readonly Dictionary<double, (int Devices, int Pads)> _rails = [];
        private bool _groundMissingWarned;

        public void Add(Device device, List<WireConnection> connections, List<string> warnings, List<UnassignedPeripheral> unassigned)
        {
            var component = device.Component;
            if (component.PowerInput == PowerInput.BatteryDirect)
            {
                AddBatteryPower(device, connections, warnings);
                return;
            }
            if (component.PowerInput.BecVolts() is not { } volts) return;

            var pads = _powerPads.Where(p => Math.Abs(p.VoltageV!.Value - volts) < VoltageTolerance).ToList();
            if (pads.Count == 0)
            {
                unassigned.Add(new UnassignedPeripheral(device.Label, $"{fc.Name} has no {volts.ToInvariant("0.#")} V pad"));
                return;
            }

            // The devices of one voltage take the pads in turn.
            var key = Math.Round(volts, 1);
            var served = _rails.GetValueOrDefault(key).Devices;
            _rails[key] = (served + 1, pads.Count);
            var pad = pads[served % pads.Count];

            var powerPin = component.Pinout?.Pads.Where(p => p.Function == PinFunction.Power)
                .OrderBy(p => p.VoltageV is { } v && Math.Abs(v - volts) < VoltageTolerance ? 0 : p.VoltageV is null ? 1 : 2).FirstOrDefault();
            connections.Add(new WireConnection(device.Label, powerPin?.Label ?? $"{volts.ToInvariant("0.#")}V (assumed)", pad.Label,
                $"{volts.ToInvariant("0.#")} V power"));

            if (_ground is null)
            {
                if (!_groundMissingWarned) warnings.Add($"{fc.Name} pinout lists no ground pad: ground wires are not planned");
                _groundMissingWarned = true;
                return;
            }
            var groundPin = component.Pinout?.Pads.FirstOrDefault(p => p.Function == PinFunction.Ground);
            connections.Add(new WireConnection(device.Label, groundPin?.Label ?? "GND (assumed)", _ground.Label, "Ground"));
        }

        public void WarnAboutSharedPads(List<string> warnings)
        {
            foreach (var (voltage, (count, padCount)) in _rails.Where(e => e.Value.Devices > e.Value.Pads))
                warnings.Add($"{count} devices share the {padCount} {voltage.ToInvariant("0.#")} V pad(s) on {fc.Name}; check the rail current with check_compatibility");
        }
    }

    /// <summary>
    /// Wired parts, one entry per unit, receiver first and GPS second so they get the lowest UARTs. A part listed twice counts
    /// as its total quantity: devices are map keys, so two equal ones would share a UART pair.
    /// </summary>
    private static List<Device> Devices(IReadOnlyList<PartQty> parts) =>
        parts.Where(p => WiredTypes.Contains(p.Component.Type))
            .GroupBy(p => p.Component.Id, StringComparer.OrdinalIgnoreCase)
            .Select(g => new PartQty(g.First().Component, g.Sum(p => p.Qty)))
            .OrderBy(p => p.Component.Type switch { ComponentType.Receiver => 0, ComponentType.Gps => 1, _ => 2 })
            .SelectMany(p => Enumerable.Range(1, p.Qty).Select(i => new Device(p.Qty > 1 ? $"{p.Component.Name} #{i}" : p.Component.Name, p.Component)))
            .ToList();

    private static void AddUart(Device device, UartPair pair, List<WireConnection> connections, List<string> warnings)
    {
        var signal = $"{pair.Name} data";
        var pads = device.Component.Pinout?.Pads;
        if (pads is null)
        {
            connections.Add(new WireConnection(device.Label, "TX (assumed)", pair.Rx.Label, signal, "crossed: device TX to controller RX"));
            connections.Add(new WireConnection(device.Label, "RX (assumed)", pair.Tx.Label, signal, "crossed: device RX to controller TX"));
            return;
        }

        var tx = pads.FirstOrDefault(p => p.Function == PinFunction.UartTx);
        var rx = pads.FirstOrDefault(p => p.Function == PinFunction.UartRx);
        var data = pads.FirstOrDefault(p => p.Function == PinFunction.Data);
        if (tx is null && rx is null && data is not null)
        {
            connections.Add(new WireConnection(device.Label, data.Label, pair.Tx.Label, signal,
                "single-wire control line (e.g. SmartAudio): uses only the TX pad of the UART"));
            return;
        }
        if (tx is null && rx is null)
        {
            warnings.Add($"{device.Label}: its pinout has no UART or data pad, so the UART connection is not planned");
            return;
        }
        if (tx is not null) connections.Add(new WireConnection(device.Label, tx.Label, pair.Rx.Label, signal, "crossed: device TX to controller RX"));
        if (rx is not null) connections.Add(new WireConnection(device.Label, rx.Label, pair.Tx.Label, signal, "crossed: device RX to controller TX"));
    }

    /// <summary>I2C is one shared bus, so every device (a compass, a barometer) goes to the same controller SDA and SCL pads.</summary>
    private static void AddI2c(Device device, PinoutPad? fcSda, PinoutPad? fcScl, string fcName, List<WireConnection> connections, List<string> warnings)
    {
        var pads = device.Component.Pinout?.Pads;
        var sda = pads?.FirstOrDefault(p => p.Function == PinFunction.I2cSda);
        var scl = pads?.FirstOrDefault(p => p.Function == PinFunction.I2cScl);
        if (sda is null || scl is null) return;
        if (fcSda is null || fcScl is null)
        {
            warnings.Add($"{device.Label} has an I2C bus (e.g. a compass) but the {fcName} pinout lists no I2C pads, so it is not wired");
            return;
        }
        connections.Add(new WireConnection(device.Label, sda.Label, fcSda.Label, "I2C data", sda.Note));
        connections.Add(new WireConnection(device.Label, scl.Label, fcScl.Label, "I2C clock", scl.Note));
    }

    private static void AddBatteryPower(Device device, List<WireConnection> connections, List<string> warnings)
    {
        var component = device.Component;
        var pads = component.Pinout?.Pads;
        var note = component is { CellsMin: { } min, CellsMax: { } max } ? $"accepts {min}–{max}S"
            : component is { InputVoltageMinV: { } vmin, InputVoltageMaxV: { } vmax } ? $"accepts {vmin.ToInvariant("0.#")}–{vmax.ToInvariant("0.#")} V"
            : "check the supply voltage range in the datasheet";
        // A part that feeds a camera lists a 5 V output pad too; the battery must never go there. The input has a range, so no single voltage.
        var inputPad = pads?.Where(p => p.Function == PinFunction.Power && !OutputLabel().IsMatch(p.Label))
            .OrderBy(p => p.VoltageV is null ? 0 : 1).FirstOrDefault();
        if (inputPad is null && pads?.Any(p => p.Function == PinFunction.Power) == true)
            warnings.Add($"{device.Label}: its pinout lists only output power pads, so the battery input pad is assumed; check it in the datasheet");
        var power = inputPad?.Label ?? "power (assumed)";
        var ground = pads?.FirstOrDefault(p => p.Function == PinFunction.Ground)?.Label ?? "GND (assumed)";
        connections.Add(new WireConnection(device.Label, power, BatteryTarget, "Battery voltage", note));
        connections.Add(new WireConnection(device.Label, ground, BatteryTarget, "Ground (battery negative)"));
    }

    /// <summary>
    /// TX/RX pad pairs of the flight controller's UARTs, ordered by UART number. A pad belongs to the group the datasheet names;
    /// when there is none, to the number in its label (Tx5 and Rx5 form UART5).
    /// </summary>
    private static List<UartPair> UartPairs(IReadOnlyList<PinoutPad> pads) =>
        pads.Where(p => p.Function is PinFunction.UartTx or PinFunction.UartRx)
            .GroupBy(GroupKey)
            .Select(g => (Key: g.Key, Tx: Pick(g, PinFunction.UartTx, g.Key), Rx: Pick(g, PinFunction.UartRx, g.Key)))
            .Where(g => g.Tx is not null && g.Rx is not null && UartGroup().IsMatch(g.Key))
            .Select(g =>
            {
                var number = Digits().Match(g.Key) is { Success: true } m ? int.Parse(m.Value, CultureInfo.InvariantCulture) : (int?)null;
                var name = !string.IsNullOrWhiteSpace(g.Tx!.Group) ? g.Tx.Group : !string.IsNullOrWhiteSpace(g.Rx!.Group) ? g.Rx.Group
                    : number is { } n ? $"UART{n}" : g.Key;
                return new UartPair(name, g.Tx, g.Rx!, number);
            })
            .OrderBy(p => p.Number ?? int.MaxValue)
            .ToList();

    /// <summary>
    /// A group can hold several pads of one function (Rx2 and an inverted Sbus pad on the same UART2 line). The pad named
    /// after the group's number wins, so the choice does not depend on the order of the pads in the catalog.
    /// </summary>
    private static PinoutPad? Pick(IEnumerable<PinoutPad> group, PinFunction function, string groupKey)
    {
        var groupNumber = Digits().Match(groupKey) is { Success: true } m ? m.Value : null;
        return group.Where(p => p.Function == function)
            .OrderBy(p => groupNumber is not null && Digits().Match(p.Label) is { Success: true } d && d.Value == groupNumber ? 0 : 1)
            .FirstOrDefault();
    }

    private static string GroupKey(PinoutPad pad) =>
        !string.IsNullOrWhiteSpace(pad.Group) ? pad.Group.Trim().ToUpperInvariant()
        : Digits().Match(pad.Label) is { Success: true } m ? m.Value
        : pad.Label.ToUpperInvariant();

    /// <summary>
    /// A TX/RX pair is a header UART when its group says so (UART5, USART1, SERIAL2) or was derived from a label number.
    /// Pairs of an onboard chip, such as the ESP8285 on the F405-WTE, are not offered to peripherals.
    /// </summary>
    [GeneratedRegex(@"^(UART|USART|SOFTSERIAL|SERIAL)\d*$|^\d+$")]
    private static partial Regex UartGroup();

    [GeneratedRegex(@"\d+")]
    private static partial Regex Digits();

    /// <summary>Labels such as "5V OUT" or "5V output" mark pads the part supplies rather than draws from.</summary>
    [GeneratedRegex(@"\bout(put)?\b", RegexOptions.IgnoreCase)]
    private static partial Regex OutputLabel();
}
