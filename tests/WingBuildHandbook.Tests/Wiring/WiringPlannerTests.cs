using FluentAssertions;
using WingBuildHandbook.Core.Catalog;
using WingBuildHandbook.Core.Extraction;
using WingBuildHandbook.Domain.Catalog;
using WingBuildHandbook.Domain.Compatibility;
using WingBuildHandbook.Domain.Wiring;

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
    public void Without_a_flight_controller_there_is_nothing_to_wire()
    {
        var plan = WiringPlanner.Plan([X(Gps())]);

        plan.Connections.Should().BeEmpty();
        plan.Warnings.Should().Contain(w => w.Contains("flight controller", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Flight_controller_without_a_pinout_cannot_be_planned_and_leaves_peripherals_unassigned()
    {
        var fc = new Component { Id = "fc", Name = "FC", Type = ComponentType.FlightController };

        var plan = WiringPlanner.Plan([X(fc), X(Gps())]);

        plan.Connections.Should().BeEmpty();
        plan.Warnings.Should().Contain(w => w.Contains("FC") && w.Contains("pinout"));
        plan.Unassigned.Should().ContainSingle(u => u.Device == "GPS" && u.Reason.Contains("pinout"));
    }

    [Fact]
    public void Receiver_gets_the_first_uart_and_gps_the_next_whatever_the_order_of_the_parts()
    {
        var plan = WiringPlanner.Plan([X(Gps()), X(Fc(null)), X(Rx())]);

        Find(plan, "RX", "TX").Target.Should().Be("Rx1");
        Find(plan, "GPS", "TX").Target.Should().Be("Rx2");
        Find(plan, "RX", "TX").Signal.Should().Be("UART1 data");
    }

    [Fact]
    public void Device_tx_goes_to_the_flight_controller_rx_pad_and_device_rx_to_the_tx_pad()
    {
        var plan = WiringPlanner.Plan([X(Fc(null)), X(Gps())]);

        Find(plan, "GPS", "TX").Target.Should().Be("Rx1");
        Find(plan, "GPS", "RX").Target.Should().Be("Tx1");
    }

    [Fact]
    public void Power_goes_to_a_flight_controller_pad_of_the_matching_voltage_and_ground_to_the_ground_pad()
    {
        var plan = WiringPlanner.Plan([X(Fc(null)), X(Gps())]);

        var power = Find(plan, "GPS", "5V");
        power.Target.Should().Be("5V");
        power.Signal.Should().Be("5 V power");
        Find(plan, "GPS", "G").Target.Should().Be("G");
        Find(plan, "GPS", "G").Signal.Should().Be("Ground");
    }

    [Fact]
    public void Devices_on_the_same_voltage_take_separate_pads_while_pads_last()
    {
        var plan = WiringPlanner.Plan([X(Fc(Verified([.. Uart(1), .. Uart(2), Pad("5V-a", PinFunction.Power, "", 5), Pad("5V-b", PinFunction.Power, "", 5), Pad("G", PinFunction.Ground)]))),
            X(Rx()), X(Gps())]);

        Find(plan, "RX", "5V").Target.Should().Be("5V-a");
        Find(plan, "GPS", "5V").Target.Should().Be("5V-b");
        plan.Warnings.Should().NotContain(w => w.Contains("share"));
    }

    [Fact]
    public void More_devices_than_pads_share_a_pad_and_the_plan_warns_about_the_rail()
    {
        var fc = Fc(Verified([.. Uart(1), .. Uart(2), Pad("5V", PinFunction.Power, "", 5), Pad("G", PinFunction.Ground)]));

        var plan = WiringPlanner.Plan([X(fc), X(Rx()), X(Gps())]);

        Find(plan, "RX", "5V").Target.Should().Be("5V");
        Find(plan, "GPS", "5V").Target.Should().Be("5V");
        plan.Warnings.Should().Contain(w => w.Contains("share") && w.Contains("5 V") && w.Contains("check_compatibility"));
    }

    [Fact]
    public void A_voltage_the_flight_controller_does_not_offer_is_reported_as_unassigned()
    {
        var needs12 = new Component
        {
            Id = "x",
            Name = "Camera 12V",
            Type = ComponentType.Camera,
            PowerInput = PowerInput.Bec12V,
            Pinout = Verified(Pad("12V", PinFunction.Power, "", 12), Pad("G", PinFunction.Ground))
        };

        var plan = WiringPlanner.Plan([X(Fc(null)), X(needs12)]);

        plan.Unassigned.Should().ContainSingle(u => u.Device == "Camera 12V" && u.Reason.Contains("12 V"));
        plan.Connections.Should().NotContain(c => c.Device == "Camera 12V");
    }

    [Fact]
    public void Peripherals_beyond_the_available_uarts_are_unassigned_with_a_warning()
    {
        var fc = Fc(Verified([.. Uart(1), .. Uart(2), Pad("5V", PinFunction.Power, "", 5), Pad("G", PinFunction.Ground)]));

        var plan = WiringPlanner.Plan([X(fc), X(Rx()), X(Gps()), X(Vtx())]);

        plan.Unassigned.Should().ContainSingle(u => u.Device == "VTX" && u.Reason.Contains("UART"));
        plan.Warnings.Should().Contain(w => w.Contains("UART") && w.Contains("2"));
        plan.Connections.Should().NotContain(c => c.Device == "VTX" && c.Signal.Contains("UART"));
    }

    [Fact]
    public void A_single_wire_data_pin_uses_the_tx_pad_of_the_assigned_uart()
    {
        var plan = WiringPlanner.Plan([X(Fc(null)), X(Vtx())]);

        var data = Find(plan, "VTX", "DATA");
        data.Target.Should().Be("Tx1");
        data.Note.Should().Contain("single-wire");
    }

    [Fact]
    public void Battery_powered_parts_connect_to_the_battery_or_pdb_with_their_cell_range()
    {
        var plan = WiringPlanner.Plan([X(Fc(null)), X(Vtx(needsUart: false))]);

        var power = Find(plan, "VTX", "DC-IN");
        power.Target.Should().Be("Battery / PDB");
        power.Note.Should().Contain("4–6S");
        Find(plan, "VTX", "GND").Target.Should().Be("Battery / PDB");
    }

    [Fact]
    public void Battery_goes_to_the_input_pad_even_when_a_5v_output_pad_is_listed_first()
    {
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

        var plan = WiringPlanner.Plan([X(Fc(null)), X(vtx)]);

        Find(plan, "VTX", "DC-IN").Target.Should().Be("Battery / PDB");
        plan.Connections.Should().NotContain(c => c.DevicePin == "5V OUT");
    }

    [Fact]
    public void Battery_never_goes_to_an_output_pad_when_that_is_all_the_pinout_lists()
    {
        var vtx = new Component
        {
            Id = "vtx",
            Name = "VTX",
            Type = ComponentType.Vtx,
            PowerInput = PowerInput.BatteryDirect,
            Pinout = Verified(Pad("5V output", PinFunction.Power, "", 5), Pad("GND", PinFunction.Ground))
        };

        var plan = WiringPlanner.Plan([X(Fc(null)), X(vtx)]);

        plan.Connections.Should().NotContain(c => c.DevicePin == "5V output");
        Find(plan, "VTX", "power (assumed)").Target.Should().Be("Battery / PDB");
        plan.Warnings.Should().Contain(w => w.Contains("VTX") && w.Contains("input"));
    }

    [Fact]
    public void Pads_without_a_printed_group_pair_by_the_number_in_their_label()
    {
        var fc = Fc(Verified(Pad("Tx5", PinFunction.UartTx), Pad("Rx5", PinFunction.UartRx), Pad("5V", PinFunction.Power, "", 5), Pad("G", PinFunction.Ground)));

        var plan = WiringPlanner.Plan([X(fc), X(Gps())]);

        Find(plan, "GPS", "TX").Target.Should().Be("Rx5");
        Find(plan, "GPS", "TX").Signal.Should().Be("UART5 data");
    }

    [Fact]
    public void An_inverted_sbus_pad_listed_before_the_numbered_rx_pad_is_not_chosen()
    {
        // The F405-WTE lists "Sbus" (UART2 RX through an inverter) in the UART2 group next to Rx2.
        var fc = Fc(Verified(Pad("Tx2", PinFunction.UartTx, "UART2"), Pad("Sbus", PinFunction.UartRx, "UART2", note: "UART2_RX + inverter"),
            Pad("Rx2", PinFunction.UartRx, "UART2"), Pad("5V", PinFunction.Power, "", 5), Pad("G", PinFunction.Ground)));

        var plan = WiringPlanner.Plan([X(fc), X(Gps())]);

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
    public void A_compass_on_i2c_is_wired_to_the_flight_controller_i2c_pads()
    {
        var fc = Fc(null, Pad("DA", PinFunction.I2cSda, "I2C1"), Pad("CL", PinFunction.I2cScl, "I2C1"));

        var plan = WiringPlanner.Plan([X(fc), X(GpsWithCompass())]);

        var sda = Find(plan, "GPS", "DA");
        sda.Target.Should().Be("DA");
        sda.Signal.Should().Be("I2C data");
        Find(plan, "GPS", "CL").Target.Should().Be("CL");
        Find(plan, "GPS", "CL").Signal.Should().Be("I2C clock");
        plan.Warnings.Should().NotContain(w => w.Contains("I2C"));
    }

    [Fact]
    public void An_i2c_device_on_a_controller_without_i2c_pads_is_not_wired_and_the_plan_says_so()
    {
        var plan = WiringPlanner.Plan([X(Fc(null)), X(GpsWithCompass())]);

        plan.Connections.Should().NotContain(c => c.Signal.StartsWith("I2C"));
        plan.Warnings.Should().Contain(w => w.Contains("GPS") && w.Contains("I2C"));
    }

    [Fact]
    public void Two_i2c_devices_share_the_one_bus_without_a_warning()
    {
        var fc = Fc(null, Pad("DA", PinFunction.I2cSda, "I2C1"), Pad("CL", PinFunction.I2cScl, "I2C1"));
        var baro = new Component
        {
            Id = "baro",
            Name = "Baro",
            Type = ComponentType.Other,
            PowerInput = PowerInput.None,
            Pinout = Verified(Pad("SDA", PinFunction.I2cSda), Pad("SCL", PinFunction.I2cScl))
        };

        var plan = WiringPlanner.Plan([X(fc), X(GpsWithCompass()), X(baro)]);

        Find(plan, "Baro", "SDA").Target.Should().Be("DA");
        Find(plan, "GPS", "DA").Target.Should().Be("DA");
        plan.Warnings.Should().NotContain(w => w.Contains("I2C"));
    }

    private static Component FcWithGpsOnUart5() => Fc(Verified([.. Uart(1), .. Uart(2), Pad("Tx5", PinFunction.UartTx, "UART5", suggestedFor: "Gps"),
        Pad("Rx5", PinFunction.UartRx, "UART5", suggestedFor: "Gps"), Pad("5V", PinFunction.Power, "", 5), Pad("G", PinFunction.Ground)]));

    [Fact]
    public void A_gps_takes_the_uart_the_controller_suggests_for_gps_and_the_others_keep_the_lowest()
    {
        var plan = WiringPlanner.Plan([X(FcWithGpsOnUart5()), X(Gps()), X(Rx()), X(Vtx())]);

        Find(plan, "RX", "TX").Target.Should().Be("Rx1");
        Find(plan, "GPS", "TX").Target.Should().Be("Rx5");
        Find(plan, "GPS", "RX").Target.Should().Be("Tx5");
        Find(plan, "VTX", "DATA").Target.Should().Be("Tx2");
        plan.Unassigned.Should().BeEmpty();
    }

    [Fact]
    public void A_suggestion_for_another_kind_of_part_is_ignored()
    {
        var fc = Fc(Verified([.. Uart(1), Pad("Tx5", PinFunction.UartTx, "UART5", suggestedFor: "Vtx"), Pad("Rx5", PinFunction.UartRx, "UART5", suggestedFor: "Vtx"),
            Pad("5V", PinFunction.Power, "", 5), Pad("G", PinFunction.Ground)]));

        var plan = WiringPlanner.Plan([X(fc), X(Gps())]);

        Find(plan, "GPS", "TX").Target.Should().Be("Rx1");
    }

    [Fact]
    public void A_second_gps_falls_back_to_the_lowest_free_uart_when_the_suggested_one_is_taken()
    {
        var plan = WiringPlanner.Plan([X(FcWithGpsOnUart5()), X(Gps(), qty: 2)]);

        Find(plan, "GPS #1", "TX").Target.Should().Be("Rx5");
        Find(plan, "GPS #2", "TX").Target.Should().Be("Rx1");
    }

    [Fact]
    public void A_receiver_does_not_take_the_uart_reserved_for_gps_even_when_it_is_the_lowest()
    {
        var fc = Fc(Verified([Pad("Tx1", PinFunction.UartTx, "UART1", suggestedFor: "Gps"), Pad("Rx1", PinFunction.UartRx, "UART1", suggestedFor: "Gps"),
            .. Uart(2), Pad("5V", PinFunction.Power, "", 5), Pad("G", PinFunction.Ground)]));

        var plan = WiringPlanner.Plan([X(fc), X(Rx()), X(Gps())]);

        Find(plan, "RX", "TX").Target.Should().Be("Rx2");
        Find(plan, "GPS", "TX").Target.Should().Be("Rx1");
    }

    [Fact]
    public void The_suggested_uart_is_not_wasted_when_there_are_more_peripherals_than_uarts()
    {
        // 2 UARTs + a GPS-suggested UART5 = 3 pairs for rx, gps and vtx; nothing may be left unassigned.
        var plan = WiringPlanner.Plan([X(FcWithGpsOnUart5()), X(Rx()), X(Gps()), X(Vtx())]);

        plan.Unassigned.Should().BeEmpty();
        plan.Warnings.Should().NotContain(w => w.Contains("UART pad pairs"));
    }

    [Fact]
    public void Two_units_of_a_part_are_numbered_and_each_gets_its_own_uart()
    {
        var plan = WiringPlanner.Plan([X(Fc(null)), X(Gps(), qty: 2)]);

        Find(plan, "GPS #1", "TX").Target.Should().Be("Rx1");
        Find(plan, "GPS #2", "TX").Target.Should().Be("Rx2");
    }

    [Fact]
    public void A_uart_peripheral_without_a_pinout_still_gets_a_uart_with_assumed_labels_and_a_warning()
    {
        var plan = WiringPlanner.Plan([X(Fc(null)), X(Gps(noPinout: true))]);

        var tx = plan.Connections.Single(c => c.Device == "GPS" && c.Target == "Rx1");
        tx.DevicePin.Should().Contain("TX").And.Contain("assumed");
        plan.Connections.Should().Contain(c => c.Device == "GPS" && c.Target == "Tx1");
        plan.Warnings.Should().Contain(w => w.Contains("No pinout") && w.Contains("GPS"));
    }

    [Fact]
    public void Pinouts_not_marked_verified_are_listed_in_one_warning()
    {
        var plan = WiringPlanner.Plan([X(Fc(null)), X(Gps(new Pinout(false, GpsPads))), X(Rx())]);

        plan.Warnings.Should().ContainSingle(w => w.Contains("not verified") && w.Contains("GPS") && !w.Contains("RX") && !w.Contains("FC"));
    }

    [Fact]
    public void Fully_verified_pinouts_give_no_verification_warning()
    {
        var plan = WiringPlanner.Plan([X(Fc(null)), X(Gps()), X(Rx())]);

        plan.Warnings.Should().NotContain(w => w.Contains("not verified"));
    }

    [Fact]
    public void Servo_and_video_wiring_is_flagged_as_not_planned()
    {
        var servo = new Component { Id = "s", Name = "Servo", Type = ComponentType.Servo, PowerInput = PowerInput.Bec5V };

        var plan = WiringPlanner.Plan([X(Fc(null)), X(servo, 2), X(Vtx(needsUart: false))]);

        plan.Warnings.Should().Contain(w => w.Contains("servo", StringComparison.OrdinalIgnoreCase) && w.Contains("not planned"));
        plan.Connections.Should().NotContain(c => c.Device.StartsWith("Servo"));
    }

    [Fact]
    public void The_same_parts_always_give_the_same_plan()
    {
        var parts = new[] { X(Gps()), X(Fc(null)), X(Rx()), X(Vtx()) };

        var first = WiringPlanner.Plan(parts);
        var second = WiringPlanner.Plan(parts);

        first.Connections.Should().Equal(second.Connections);
        first.Warnings.Should().Equal(second.Warnings);
    }

    [Fact]
    public void An_onboard_chip_uart_is_not_offered_to_peripherals()
    {
        // The F405-WTE lists ETx/ERx for its ESP8285 Wi-Fi chip: pads that look like a UART pair but are not header pins.
        var fc = Fc(Verified([.. Uart(1), Pad("ETx", PinFunction.UartTx, "ESP8285"), Pad("ERx", PinFunction.UartRx, "ESP8285"),
            Pad("5V", PinFunction.Power, "", 5), Pad("G", PinFunction.Ground)]));

        var plan = WiringPlanner.Plan([X(fc), X(Rx()), X(Gps())]);

        plan.Connections.Should().NotContain(c => c.Target == "ETx" || c.Target == "ERx");
        plan.Unassigned.Should().ContainSingle(u => u.Device == "GPS" && u.Reason.Contains("UART"));
        plan.Warnings.Should().Contain(w => w.Contains("only 1 UART pad pair"));
    }
}
