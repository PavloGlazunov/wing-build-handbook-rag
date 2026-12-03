namespace WingBuildHandbook.Domain.Catalog;

/// <summary>
/// One catalog entry (data/catalog/&lt;id&gt;.json). Every spec field is nullable because datasheets are
/// incomplete; rules treat null as "unknown", never as a failure. Type-specific fields are grouped at the end.
/// </summary>
public sealed class Component
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string? Manufacturer { get; init; }
    public required ComponentType Type { get; init; }

    public double? WeightGrams { get; init; }
    public PowerInput PowerInput { get; init; } = PowerInput.None;
    public int? CellsMin { get; init; }
    public int? CellsMax { get; init; }
    public double? InputVoltageMinV { get; init; }
    public double? InputVoltageMaxV { get; init; }
    public double? CurrentDrawA { get; init; }

    public int? UartCount { get; init; }
    public bool NeedsUart { get; init; }
    public int? ServoOutputs { get; init; }
    public int? MotorOutputs { get; init; }

    public IReadOnlyList<string> Protocols { get; init; } = [];
    public FrequencyBand? FrequencyBand { get; init; }
    public int? OutputPowerMw { get; init; }
    /// <summary>Receiver sensitivity in dBm (negative; lower is better). Hand-entered: datasheets rarely print it.</summary>
    public double? SensitivityDbm { get; init; }
    /// <summary>Gain in dBi of the antenna fitted to this part (receiver or video transmitter).</summary>
    public double? AntennaGainDbi { get; init; }
    public VideoSystem VideoSystem { get; init; } = VideoSystem.None;
    public IReadOnlyList<BecOutput> BecOutputs { get; init; } = [];

    // battery
    public int? CapacityMah { get; init; }
    public Chemistry? Chemistry { get; init; }
    public double? NominalCellV { get; init; }

    // motor
    public int? Kv { get; init; }
    public double? MaxCurrentA { get; init; }
    public double? MaxThrustG { get; init; }
    public double? PropDiameterIn { get; init; }
    public double? PropPitchIn { get; init; }

    // airframe
    public double? WingspanMm { get; init; }
    public double? WingAreaDm2 { get; init; }
    public double? LiftCoefficientCl { get; init; }
    public double? MaxTakeoffWeightG { get; init; }
    public double? EmptyWeightG { get; init; }
    /// <summary>Zero-lift (parasitic) drag coefficient of the whole airframe; the estimator assumes a default when null.</summary>
    public double? Cd0 { get; init; }
    public MissionPreset? MissionPreset { get; init; }

    /// <summary>Pads and pins for wiring plans; null until extracted or written by hand.</summary>
    public Pinout? Pinout { get; init; }

    public IReadOnlyList<string> Features { get; init; } = [];
    public string? Notes { get; init; }
    public string? SourceFile { get; init; }

    public bool HasProtocol(string protocol) => Protocols.Any(p => ProtocolNames.Same(p, protocol));
}
