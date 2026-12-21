using FluentAssertions;
using WingBuildHandbook.Domain.Catalog;
using WingBuildHandbook.Domain.Compatibility;
using WingBuildHandbook.Domain.Wiring;
using WingBuildHandbook.Tests.Fakes;

namespace WingBuildHandbook.Tests.Wiring;

public class WiringPlannerTests
{
    private static PinoutPad Pad(string label, PinFunction function, string group = "", double? volts = null, string note = "", string suggestedFor = "") =>
        new(label, function, group, volts, note, suggestedFor);

    private static Pinout Verified(params PinoutPad[] pads) => new(true, pads);

    private static PinoutPad[] Uart(int n) =>
        [Pad($"Tx{n}", PinFunction.UartTx, $"UART{n}"), Pad($"Rx{n}", PinFunction.UartRx, $"UART{n}")];

    private static Component Fc(Pinout? pinout, params PinoutPad[] extra) => new()
    {
        Id = "fc",
        Name = "FC",
        Type = ComponentType.FlightController,
        PowerInput = PowerInput.BatteryDirect,
        Pinout = pinout ?? Verified([.. Uart(1), .. Uart(2), .. Uart(5), Pad("5V", PinFunction.Power, "", 5), Pad("5V", PinFunction.Power, "", 5),
            Pad("4V5", PinFunction.Power, "", 4.5), Pad("9V", PinFunction.Power, "", 9), Pad("G", PinFunction.Ground), .. extra]),
    };

    private static readonly PinoutPad[] GpsPads =
        [Pad("5V", PinFunction.Power, "", 5), Pad("RX", PinFunction.UartRx), Pad("TX", PinFunction.UartTx), Pad("G", PinFunction.Ground)];

    private static Component Gps(Pinout? pinout = null, bool noPinout = false) => new()
    {
        Id = "gps",
        Name = "GPS",
        Type = ComponentType.Gps,
        PowerInput = PowerInput.Bec5V,
        NeedsUart = true,
        Pinout = noPinout ? null : pinout ?? Verified(GpsPads),
    };

    private static Component Rx(Pinout? pinout = null) => new()
    {
        Id = "rx",
        Name = "RX",
        Type = ComponentType.Receiver,
        PowerInput = PowerInput.Bec5V,
        NeedsUart = true,
        Pinout = pinout ?? Verified(Pad("RX", PinFunction.UartRx), Pad("TX", PinFunction.UartTx), Pad("5V", PinFunction.Power, "", 5), Pad("GND", PinFunction.Ground)),
    };

    private static Component Vtx(bool needsUart = true) => new()
    {
        Id = "vtx",
        Name = "VTX",
        Type = ComponentType.Vtx,
        PowerInput = PowerInput.BatteryDirect,
        NeedsUart = needsUart,
        CellsMin = 4,
        CellsMax = 6,
        VideoSystem = VideoSystem.Analog,
        Pinout = Verified(Pad("DC-IN", PinFunction.Power), Pad("GND", PinFunction.Ground), Pad("DATA", PinFunction.Data), Pad("VIDEO IN", PinFunction.Video)),
    };

    private static PartQty X(Component c, int qty = 1) => new(c, qty);

    private static WireConnection Find(WiringPlan plan, string device, string pin) =>
        plan.Connections.Single(c => c.Device == device && c.DevicePin == pin);

    [Fact]
    public void Plan_BatteryInputRangeUnderUkrainianCulture_WritesDecimalDot()
    {
        // Arrange
        using var culture = new CultureScope("uk-UA");
        var regulator = new Component
        {
            Id = "reg",
            Name = "Regulator",
            Type = ComponentType.Other,
            PowerInput = PowerInput.BatteryDirect,
            InputVoltageMinV = 3.5,
            InputVoltageMaxV = 5.5,
            Pinout = Verified(Pad("VIN", PinFunction.Power), Pad("GND", PinFunction.Ground)),
        };

        // Act
        var plan = WiringPlanner.Plan([X(Fc(null)), X(regulator)]);

        // Assert
        Find(plan, "Regulator", "VIN").Note.Should().Be("accepts 3.5–5.5 V");
    }

    [Fact]
    public void Plan_SamePartListedTwice_WiresItAsQuantityTwo()
    {
        // Arrange
        PartQty[] parts = [X(Fc(null)), X(Gps()), X(Gps())];

        // Act
        var plan = WiringPlanner.Plan(parts);

        // Assert
        Find(plan, "GPS #1", "TX").Target.Should().Be("Rx1");
        Find(plan, "GPS #2", "TX").Target.Should().Be("Rx2");
        plan.Connections.Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void Plan_NoFlightController_WarnsNothingToWire()
    {
        // Arrange
        PartQty[] parts = [X(Gps())];

        // Act
        var plan = WiringPlanner.Plan(parts);

        // Assert
        plan.Connections.Should().BeEmpty();
        plan.Warnings.Should().Contain(w => w.Contains("flight controller", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Plan_FlightControllerWithoutPinout_LeavesPeripheralsUnassigned()
    {
        // Arrange
        var fc = new Component { Id = "fc", Name = "FC", Type = ComponentType.FlightController };

        // Act
        var plan = WiringPlanner.Plan([X(fc), X(Gps())]);

        // Assert
        plan.Connections.Should().BeEmpty();
        plan.Warnings.Should().Contain(w => w.Contains("FC") && w.Contains("pinout"));
        plan.Unassigned.Should().ContainSingle(u => u.Device == "GPS" && u.Reason.Contains("pinout"));
    }

    [Fact]
    public void Plan_ReceiverAndGpsInAnyOrder_ReceiverGetsFirstUartAndGpsNext()
    {
        // Arrange
        PartQty[] parts = [X(Gps()), X(Fc(null)), X(Rx())];

        // Act
        var plan = WiringPlanner.Plan(parts);

        // Assert
        Find(plan, "RX", "TX").Target.Should().Be("Rx1");
        Find(plan, "GPS", "TX").Target.Should().Be("Rx2");
        Find(plan, "RX", "TX").Signal.Should().Be("UART1 data");
    }

    [Fact]
    public void Plan_GpsOnFlightController_CrossesTxToRxPadAndRxToTxPad()
    {
        // Arrange
        PartQty[] parts = [X(Fc(null)), X(Gps())];

        // Act
        var plan = WiringPlanner.Plan(parts);

        // Assert
        Find(plan, "GPS", "TX").Target.Should().Be("Rx1");
        Find(plan, "GPS", "RX").Target.Should().Be("Tx1");
    }

    [Fact]
    public void Plan_GpsPowerAndGround_UsesPadOfMatchingVoltageAndGroundPad()
    {
        // Arrange
        PartQty[] parts = [X(Fc(null)), X(Gps())];

        // Act
        var plan = WiringPlanner.Plan(parts);

        // Assert
        var power = Find(plan, "GPS", "5V");
        power.Target.Should().Be("5V");
        power.Signal.Should().Be("5 V power");
        Find(plan, "GPS", "G").Target.Should().Be("G");
        Find(plan, "GPS", "G").Signal.Should().Be("Ground");
    }

    [Fact]
    public void Plan_DevicesOnSameVoltageWithEnoughPads_UsesSeparatePads()
    {
        // Arrange
        var fc = Fc(Verified([.. Uart(1), .. Uart(2), Pad("5V-a", PinFunction.Power, "", 5), Pad("5V-b", PinFunction.Power, "", 5), Pad("G", PinFunction.Ground)]));

        // Act
        var plan = WiringPlanner.Plan([X(fc), X(Rx()), X(Gps())]);

        // Assert
        Find(plan, "RX", "5V").Target.Should().Be("5V-a");
        Find(plan, "GPS", "5V").Target.Should().Be("5V-b");
        plan.Warnings.Should().NotContain(w => w.Contains("share"));
    }

    [Fact]
    public void Plan_MoreDevicesThanPowerPads_SharesPadAndWarnsAboutRail()
    {
        // Arrange
        var fc = Fc(Verified([.. Uart(1), .. Uart(2), Pad("5V", PinFunction.Power, "", 5), Pad("G", PinFunction.Ground)]));

        // Act
        var plan = WiringPlanner.Plan([X(fc), X(Rx()), X(Gps())]);

        // Assert
        Find(plan, "RX", "5V").Target.Should().Be("5V");
        Find(plan, "GPS", "5V").Target.Should().Be("5V");
        plan.Warnings.Should().Contain(w => w.Contains("share") && w.Contains("5 V") && w.Contains("check_compatibility"));
    }

    [Fact]
    public void Plan_VoltageNotOfferedByFlightController_ReportsPartUnassigned()
    {
        // Arrange
        var needs12 = new Component
        {
            Id = "x",
            Name = "Camera 12V",
            Type = ComponentType.Camera,
            PowerInput = PowerInput.Bec12V,
            Pinout = Verified(Pad("12V", PinFunction.Power, "", 12), Pad("G", PinFunction.Ground))
        };

        // Act
        var plan = WiringPlanner.Plan([X(Fc(null)), X(needs12)]);

        // Assert
        plan.Unassigned.Should().ContainSingle(u => u.Device == "Camera 12V" && u.Reason.Contains("12 V"));
        plan.Connections.Should().NotContain(c => c.Device == "Camera 12V");
    }

    [Fact]
    public void Plan_MorePeripheralsThanUarts_LeavesExtraUnassignedWithWarning()
    {
        // Arrange
        var fc = Fc(Verified([.. Uart(1), .. Uart(2), Pad("5V", PinFunction.Power, "", 5), Pad("G", PinFunction.Ground)]));

        // Act
        var plan = WiringPlanner.Plan([X(fc), X(Rx()), X(Gps()), X(Vtx())]);

        // Assert
        plan.Unassigned.Should().ContainSingle(u => u.Device == "VTX" && u.Reason.Contains("UART"));
        plan.Warnings.Should().Contain(w => w.Contains("UART") && w.Contains('2'));
        plan.Connections.Should().NotContain(c => c.Device == "VTX" && c.Signal.Contains("UART"));
    }

    [Fact]
    public void Plan_SingleWireDataPin_UsesTxPadOfAssignedUart()
    {
        // Arrange
        PartQty[] parts = [X(Fc(null)), X(Vtx())];

        // Act
        var plan = WiringPlanner.Plan(parts);

        // Assert
        var data = Find(plan, "VTX", "DATA");
        data.Target.Should().Be("Tx1");
        data.Note.Should().Contain("single-wire");
    }

    [Fact]
    public void Plan_BatteryPoweredVtx_ConnectsToBatteryOrPdbWithCellRange()
    {
        // Arrange
        PartQty[] parts = [X(Fc(null)), X(Vtx(needsUart: false))];

        // Act
        var plan = WiringPlanner.Plan(parts);

        // Assert
        var power = Find(plan, "VTX", "DC-IN");
        power.Target.Should().Be("Battery / PDB");
        power.Note.Should().Contain("4–6S");
        Find(plan, "VTX", "GND").Target.Should().Be("Battery / PDB");
    }

    [Fact]
    public void Plan_FiveVoltOutputPadListedBeforeInputPad_ConnectsBatteryToInputPad()
    {
        // Arrange
        // A VTX that powers a camera lists its 5 V output; wiring the battery there would destroy the camera.
        var vtx = new Component
        {
            Id = "vtx",
            Name = "VTX",
            Type = ComponentType.Vtx,
            PowerInput = PowerInput.BatteryDirect,
            CellsMin = 4,
            CellsMax = 6,
            Pinout = Verified(Pad("5V OUT", PinFunction.Power, "", 5, "for camera use only"), Pad("DC-IN", PinFunction.Power), Pad("GND", PinFunction.Ground))
        };

        // Act
        var plan = WiringPlanner.Plan([X(Fc(null)), X(vtx)]);

        // Assert
        Find(plan, "VTX", "DC-IN").Target.Should().Be("Battery / PDB");
        plan.Connections.Should().NotContain(c => c.DevicePin == "5V OUT");
    }

    [Fact]
    public void Plan_PinoutListsOnlyOutputPad_NeverWiresBatteryToOutputPad()
    {
        // Arrange
        var vtx = new Component
        {
            Id = "vtx",
            Name = "VTX",
            Type = ComponentType.Vtx,
            PowerInput = PowerInput.BatteryDirect,
            Pinout = Verified(Pad("5V output", PinFunction.Power, "", 5), Pad("GND", PinFunction.Ground))
        };

        // Act
        var plan = WiringPlanner.Plan([X(Fc(null)), X(vtx)]);

        // Assert
        plan.Connections.Should().NotContain(c => c.DevicePin == "5V output");
        Find(plan, "VTX", "power (assumed)").Target.Should().Be("Battery / PDB");
        plan.Warnings.Should().Contain(w => w.Contains("VTX") && w.Contains("input"));
    }

    [Fact]
    public void Plan_PadsWithoutPrintedGroup_PairsByNumberInLabel()
    {
        // Arrange
        var fc = Fc(Verified(Pad("Tx5", PinFunction.UartTx), Pad("Rx5", PinFunction.UartRx), Pad("5V", PinFunction.Power, "", 5), Pad("G", PinFunction.Ground)));

        // Act
        var plan = WiringPlanner.Plan([X(fc), X(Gps())]);

        // Assert
        Find(plan, "GPS", "TX").Target.Should().Be("Rx5");
        Find(plan, "GPS", "TX").Signal.Should().Be("UART5 data");
    }

    [Fact]
    public void Plan_InvertedSbusPadListedBeforeNumberedRx_ChoosesNumberedRxPad()
    {
        // Arrange
        // The F405-WTE lists "Sbus" (UART2 RX through an inverter) in the UART2 group next to Rx2.
        var fc = Fc(Verified(Pad("Tx2", PinFunction.UartTx, "UART2"), Pad("Sbus", PinFunction.UartRx, "UART2", note: "UART2_RX + inverter"),
            Pad("Rx2", PinFunction.UartRx, "UART2"), Pad("5V", PinFunction.Power, "", 5), Pad("G", PinFunction.Ground)));

        // Act
        var plan = WiringPlanner.Plan([X(fc), X(Gps())]);

        // Assert
        Find(plan, "GPS", "TX").Target.Should().Be("Rx2");
    }

    private static Component GpsWithCompass() => new()
    {
        Id = "gps",
        Name = "GPS",
        Type = ComponentType.Gps,
        PowerInput = PowerInput.Bec5V,
        NeedsUart = true,
        Pinout = Verified([.. GpsPads, Pad("DA", PinFunction.I2cSda, "I2C", note: "Compass"), Pad("CL", PinFunction.I2cScl, "I2C", note: "Compass")]),
    };

    [Fact]
    public void Plan_CompassOnI2c_WiresToFlightControllerI2cPads()
    {
        // Arrange
        var fc = Fc(null, Pad("DA", PinFunction.I2cSda, "I2C1"), Pad("CL", PinFunction.I2cScl, "I2C1"));

        // Act
        var plan = WiringPlanner.Plan([X(fc), X(GpsWithCompass())]);

        // Assert
        var sda = Find(plan, "GPS", "DA");
        sda.Target.Should().Be("DA");
        sda.Signal.Should().Be("I2C data");
        Find(plan, "GPS", "CL").Target.Should().Be("CL");
        Find(plan, "GPS", "CL").Signal.Should().Be("I2C clock");
        plan.Warnings.Should().NotContain(w => w.Contains("I2C"));
    }

    [Fact]
    public void Plan_I2cDeviceOnControllerWithoutI2cPads_SkipsWiringAndWarns()
    {
        // Arrange
        PartQty[] parts = [X(Fc(null)), X(GpsWithCompass())];

        // Act
        var plan = WiringPlanner.Plan(parts);

        // Assert
        plan.Connections.Should().NotContain(c => c.Signal.StartsWith("I2C"));
        plan.Warnings.Should().Contain(w => w.Contains("GPS") && w.Contains("I2C"));
    }

    [Fact]
    public void Plan_TwoI2cDevices_ShareOneBusWithoutWarning()
    {
        // Arrange
        var fc = Fc(null, Pad("DA", PinFunction.I2cSda, "I2C1"), Pad("CL", PinFunction.I2cScl, "I2C1"));
        var baro = new Component
        {
            Id = "baro",
            Name = "Baro",
            Type = ComponentType.Other,
            PowerInput = PowerInput.None,
            Pinout = Verified(Pad("SDA", PinFunction.I2cSda), Pad("SCL", PinFunction.I2cScl))
        };

        // Act
        var plan = WiringPlanner.Plan([X(fc), X(GpsWithCompass()), X(baro)]);

        // Assert
        Find(plan, "Baro", "SDA").Target.Should().Be("DA");
        Find(plan, "GPS", "DA").Target.Should().Be("DA");
        plan.Warnings.Should().NotContain(w => w.Contains("I2C"));
    }

    private static Component FcWithGpsOnUart5() => Fc(Verified([.. Uart(1), .. Uart(2), Pad("Tx5", PinFunction.UartTx, "UART5", suggestedFor: "Gps"),
        Pad("Rx5", PinFunction.UartRx, "UART5", suggestedFor: "Gps"), Pad("5V", PinFunction.Power, "", 5), Pad("G", PinFunction.Ground)]));

    [Fact]
    public void Plan_UartSuggestedForGps_GpsTakesItAndOthersKeepLowest()
    {
        // Arrange
        PartQty[] parts = [X(FcWithGpsOnUart5()), X(Gps()), X(Rx()), X(Vtx())];

        // Act
        var plan = WiringPlanner.Plan(parts);

        // Assert
        Find(plan, "RX", "TX").Target.Should().Be("Rx1");
        Find(plan, "GPS", "TX").Target.Should().Be("Rx5");
        Find(plan, "GPS", "RX").Target.Should().Be("Tx5");
        Find(plan, "VTX", "DATA").Target.Should().Be("Tx2");
        plan.Unassigned.Should().BeEmpty();
    }

    [Fact]
    public void Plan_UartSuggestedForAnotherPartKind_IgnoresSuggestion()
    {
        // Arrange
        var fc = Fc(Verified([.. Uart(1), Pad("Tx5", PinFunction.UartTx, "UART5", suggestedFor: "Vtx"), Pad("Rx5", PinFunction.UartRx, "UART5", suggestedFor: "Vtx"),
            Pad("5V", PinFunction.Power, "", 5), Pad("G", PinFunction.Ground)]));

        // Act
        var plan = WiringPlanner.Plan([X(fc), X(Gps())]);

        // Assert
        Find(plan, "GPS", "TX").Target.Should().Be("Rx1");
    }

    [Fact]
    public void Plan_SecondGpsWithSuggestedUartTaken_FallsBackToLowestFreeUart()
    {
        // Arrange
        PartQty[] parts = [X(FcWithGpsOnUart5()), X(Gps(), qty: 2)];

        // Act
        var plan = WiringPlanner.Plan(parts);

        // Assert
        Find(plan, "GPS #1", "TX").Target.Should().Be("Rx5");
        Find(plan, "GPS #2", "TX").Target.Should().Be("Rx1");
    }

    [Fact]
    public void Plan_UartReservedForGpsIsLowest_ReceiverDoesNotTakeIt()
    {
        // Arrange
        var fc = Fc(Verified([Pad("Tx1", PinFunction.UartTx, "UART1", suggestedFor: "Gps"), Pad("Rx1", PinFunction.UartRx, "UART1", suggestedFor: "Gps"),
            .. Uart(2), Pad("5V", PinFunction.Power, "", 5), Pad("G", PinFunction.Ground)]));

        // Act
        var plan = WiringPlanner.Plan([X(fc), X(Rx()), X(Gps())]);

        // Assert
        Find(plan, "RX", "TX").Target.Should().Be("Rx2");
        Find(plan, "GPS", "TX").Target.Should().Be("Rx1");
    }

    [Fact]
    public void Plan_MorePeripheralsThanUartsWithSuggestedUart_LeavesNothingUnassigned()
    {
        // Arrange
        // 2 UARTs + a GPS-suggested UART5 = 3 pairs for rx, gps and vtx; nothing may be left unassigned.
        PartQty[] parts = [X(FcWithGpsOnUart5()), X(Rx()), X(Gps()), X(Vtx())];

        // Act
        var plan = WiringPlanner.Plan(parts);

        // Assert
        plan.Unassigned.Should().BeEmpty();
        plan.Warnings.Should().NotContain(w => w.Contains("UART pad pairs"));
    }

    [Fact]
    public void Plan_TwoUnitsOfPart_NumbersUnitsAndGivesEachOwnUart()
    {
        // Arrange
        PartQty[] parts = [X(Fc(null)), X(Gps(), qty: 2)];

        // Act
        var plan = WiringPlanner.Plan(parts);

        // Assert
        Find(plan, "GPS #1", "TX").Target.Should().Be("Rx1");
        Find(plan, "GPS #2", "TX").Target.Should().Be("Rx2");
    }

    [Fact]
    public void Plan_UartPeripheralWithoutPinout_AssignsUartWithAssumedLabelsAndWarns()
    {
        // Arrange
        PartQty[] parts = [X(Fc(null)), X(Gps(noPinout: true))];

        // Act
        var plan = WiringPlanner.Plan(parts);

        // Assert
        var tx = plan.Connections.Single(c => c.Device == "GPS" && c.Target == "Rx1");
        tx.DevicePin.Should().Contain("TX").And.Contain("assumed");
        plan.Connections.Should().Contain(c => c.Device == "GPS" && c.Target == "Tx1");
        plan.Warnings.Should().Contain(w => w.Contains("No pinout") && w.Contains("GPS"));
    }

    [Fact]
    public void Plan_UnverifiedPinout_ListsItInOneWarning()
    {
        // Arrange
        PartQty[] parts = [X(Fc(null)), X(Gps(new Pinout(false, GpsPads))), X(Rx())];

        // Act
        var plan = WiringPlanner.Plan(parts);

        // Assert
        plan.Warnings.Should().ContainSingle(w => w.Contains("not verified") && w.Contains("GPS") && !w.Contains("RX") && !w.Contains("FC"));
    }

    [Fact]
    public void Plan_AllPinoutsVerified_GivesNoVerificationWarning()
    {
        // Arrange
        PartQty[] parts = [X(Fc(null)), X(Gps()), X(Rx())];

        // Act
        var plan = WiringPlanner.Plan(parts);

        // Assert
        plan.Warnings.Should().NotContain(w => w.Contains("not verified"));
    }

    [Fact]
    public void Plan_ServoAndVideoParts_FlagsServoWiringAsNotPlanned()
    {
        // Arrange
        var servo = new Component { Id = "s", Name = "Servo", Type = ComponentType.Servo, PowerInput = PowerInput.Bec5V };

        // Act
        var plan = WiringPlanner.Plan([X(Fc(null)), X(servo, 2), X(Vtx(needsUart: false))]);

        // Assert
        plan.Warnings.Should().Contain(w => w.Contains("servo", StringComparison.OrdinalIgnoreCase) && w.Contains("not planned"));
        plan.Connections.Should().NotContain(c => c.Device.StartsWith("Servo"));
    }

    [Fact]
    public void Plan_SamePartsPlannedTwice_ReturnsSamePlan()
    {
        // Arrange
        var parts = new[] { X(Gps()), X(Fc(null)), X(Rx()), X(Vtx()) };

        // Act
        var first = WiringPlanner.Plan(parts);
        var second = WiringPlanner.Plan(parts);

        // Assert
        first.Connections.Should().Equal(second.Connections);
        first.Warnings.Should().Equal(second.Warnings);
    }

    [Fact]
    public void Plan_OnboardChipUart_IsNotOfferedToPeripherals()
    {
        // Arrange
        // The F405-WTE lists ETx/ERx for its ESP8285 Wi-Fi chip: pads that look like a UART pair but are not header pins.
        var fc = Fc(Verified([.. Uart(1), Pad("ETx", PinFunction.UartTx, "ESP8285"), Pad("ERx", PinFunction.UartRx, "ESP8285"),
            Pad("5V", PinFunction.Power, "", 5), Pad("G", PinFunction.Ground)]));

        // Act
        var plan = WiringPlanner.Plan([X(fc), X(Rx()), X(Gps())]);

        // Assert
        plan.Connections.Should().NotContain(c => c.Target == "ETx" || c.Target == "ERx");
        plan.Unassigned.Should().ContainSingle(u => u.Device == "GPS" && u.Reason.Contains("UART"));
        plan.Warnings.Should().Contain(w => w.Contains("only 1 UART pad pair"));
    }
}
