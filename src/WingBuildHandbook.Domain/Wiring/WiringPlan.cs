namespace WingBuildHandbook.Domain.Wiring;

/// <param name="Device">The part, numbered when the list holds several of it ("GPS #2").</param>
/// <param name="DevicePin">The pad or pin on the part, as printed; "(assumed)" when the catalog has no pinout for it.</param>
/// <param name="Target">The flight controller pad, or "Battery / PDB".</param>
/// <param name="Signal">What the wire carries, e.g. "UART5 data", "5 V power", "Ground".</param>
public sealed record WireConnection(string Device, string DevicePin, string Target, string Signal, string Note = "");

/// <summary>A part that could not be wired, with the reason (no free UART, no pad of the needed voltage, no pinout).</summary>
public sealed record UnassignedPeripheral(string Device, string Reason);

public sealed record WiringPlan(
    IReadOnlyList<WireConnection> Connections,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<UnassignedPeripheral> Unassigned,
    string? FlightController = null);
