using WingBuildHandbook.Core.Catalog;
using WingBuildHandbook.Core.Extraction;
using WingBuildHandbook.Domain.Catalog;
using WingBuildHandbook.Domain.Compatibility;

namespace WingBuildHandbook.Tests.Compatibility;

/// <summary>Compact builders for rule tests; every value not passed stays null/unknown.</summary>
internal static class TestComponents
{
    public static Component Fc(int? cellsMin = 3, int? cellsMax = 6, int? uarts = 6, int? servoOutputs = 4, int? motorOutputs = 2,
        string[]? protocols = null, params BecOutput[] becs) => new()
        {
            Id = "fc",
            Name = "FC",
            Type = ComponentType.FlightController,
            PowerInput = PowerInput.BatteryDirect,
            CellsMin = cellsMin,
            CellsMax = cellsMax,
            UartCount = uarts,
            ServoOutputs = servoOutputs,
            MotorOutputs = motorOutputs,
            Protocols = protocols ?? ["CRSF", "SBUS", "UBLOX", "DShot", "PWM"],
            BecOutputs = becs,
            WeightGrams = 10,
        };

    public static Component Battery(int cells = 4, double weight = 500) => new()
    {
        Id = "bat",
        Name = "Battery",
        Type = ComponentType.Battery,
        CellsMin = cells,
        CellsMax = cells,
        WeightGrams = weight,
        CapacityMah = 8000,
        Chemistry = Chemistry.LiIon,
        NominalCellV = 3.6,
    };

    public static Component Servo(PowerInput power = PowerInput.Bec5V, double? currentA = 0.6) => new()
    {
        Id = "servo",
        Name = "Servo",
        Type = ComponentType.Servo,
        PowerInput = power,
        CurrentDrawA = currentA,
        WeightGrams = 9,
    };

    public static Component Gps(string[]? protocols = null, double? currentA = 0.05) => new()
    {
        Id = "gps",
        Name = "GPS",
        Type = ComponentType.Gps,
        PowerInput = PowerInput.Bec5V,
        NeedsUart = true,
        Protocols = protocols ?? ["UBLOX", "NMEA"],
        CurrentDrawA = currentA,
        WeightGrams = 10,
    };

    public static Component Rx(string[]? protocols = null, FrequencyBand? band = null, double? sensitivityDbm = null) => new()
    {
        Id = "rx",
        Name = "RX",
        Type = ComponentType.Receiver,
        PowerInput = PowerInput.Bec5V,
        NeedsUart = true,
        Protocols = protocols ?? ["CRSF"],
        CurrentDrawA = 0.1,
        WeightGrams = 2,
        FrequencyBand = band,
        SensitivityDbm = sensitivityDbm,
    };

    public static Component Vtx(VideoSystem video = VideoSystem.DigitalHd, bool needsUart = true, int? powerMw = null,
        FrequencyBand? band = null, double? currentA = null) => new()
        {
            Id = "vtx",
            Name = "VTX",
            Type = ComponentType.Vtx,
            PowerInput = PowerInput.BatteryDirect,
            CellsMin = 2,
            CellsMax = 6,
            NeedsUart = needsUart,
            VideoSystem = video,
            WeightGrams = 30,
            OutputPowerMw = powerMw,
            FrequencyBand = band,
            CurrentDrawA = currentA,
        };

    public static Component Camera(VideoSystem video = VideoSystem.DigitalHd) => new()
    {
        Id = "cam",
        Name = "Camera",
        Type = ComponentType.Camera,
        PowerInput = PowerInput.None,
        VideoSystem = video,
        WeightGrams = 8,
    };

    public static Component Esc(string[]? protocols = null, bool telemetry = false, params BecOutput[] becs) => new()
    {
        Id = "esc",
        Name = "ESC",
        Type = ComponentType.Esc,
        PowerInput = PowerInput.BatteryDirect,
        CellsMin = 2,
        CellsMax = 6,
        NeedsUart = telemetry,
        Protocols = protocols ?? ["DShot", "PWM"],
        BecOutputs = becs,
        WeightGrams = 30,
    };

    public static Component Motor(double? thrust = 1800, double weight = 100) => new()
    {
        Id = "motor",
        Name = "Motor",
        Type = ComponentType.Motor,
        PowerInput = PowerInput.BatteryDirect,
        CellsMin = 3,
        CellsMax = 4,
        MaxThrustG = thrust,
        MaxCurrentA = 35,
        WeightGrams = weight,
    };

    public static Component Airframe(double? mtow = 1100, double? areaDm2 = 23, double? cl = 1.0, double weight = 500,
        MissionPreset? preset = MissionPreset.LongRange, double? cd0 = null, double? spanMm = 860) => new()
        {
            Id = "wing",
            Name = "Airframe",
            Type = ComponentType.Airframe,
            PowerInput = PowerInput.None,
            WeightGrams = weight,
            WingspanMm = spanMm,
            WingAreaDm2 = areaDm2,
            Cd0 = cd0,
            LiftCoefficientCl = cl,
            MaxTakeoffWeightG = mtow,
            EmptyWeightG = weight,
            MissionPreset = preset,
        };

    public static PartQty X(this Component c, int qty = 1) => new(c, qty);
}
