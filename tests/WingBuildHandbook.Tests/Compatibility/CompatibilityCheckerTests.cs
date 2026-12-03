using FluentAssertions;
using WingBuildHandbook.Core.Catalog;
using WingBuildHandbook.Core.Extraction;
using WingBuildHandbook.Domain.Catalog;
using WingBuildHandbook.Domain.Compatibility;
using static WingBuildHandbook.Tests.Compatibility.TestComponents;

namespace WingBuildHandbook.Tests.Compatibility;

public class CompatibilityCheckerTests
{
    private static CompatibilityIssue Rule(IReadOnlyList<CompatibilityIssue> issues, string rule) =>
        issues.Should().ContainSingle(i => i.Rule == rule, $"rule {rule} must emit exactly one issue").Subject;

    private static BecOutput Bec5(double amps = 2) => new(5, amps);

    // power.battery-direct
    [Fact]
    public void BatteryDirect_fc_within_cells_is_ok() =>
        Rule(CompatibilityChecker.Check([Fc().X(), Battery(4).X()]), "power.battery-direct").Severity.Should().Be(Severity.Ok);

    [Fact]
    public void BatteryDirect_fc_outside_cells_fails()
    {
        var issue = Rule(CompatibilityChecker.Check([Fc(cellsMin: 3, cellsMax: 4).X(), Battery(6).X()]), "power.battery-direct");
        issue.Severity.Should().Be(Severity.Fail);
        issue.ComponentIds.Should().Contain("fc");
        issue.Message.Should().Contain("6S");
    }

    [Fact]
    public void BatteryDirect_without_cells_is_unknown() =>
        Rule(CompatibilityChecker.Check([Fc(cellsMin: null, cellsMax: null).X(), Battery(4).X()]), "power.battery-direct").Severity.Should().Be(Severity.Unknown);

    [Fact]
    public void BatteryDirect_rule_absent_without_battery() =>
        CompatibilityChecker.Check([Fc().X()]).Should().NotContain(i => i.Rule == "power.battery-direct");

    // power.bec
    [Fact]
    public void Bec_servos_sum_within_capacity_is_ok() =>
        Rule(CompatibilityChecker.Check([Fc(becs: Bec5(2)).X(), Servo().X(2)]), "power.bec").Severity.Should().Be(Severity.Ok);

    [Fact]
    public void Bec_servos_over_capacity_fails()
    {
        var issue = Rule(CompatibilityChecker.Check([Fc(becs: Bec5(2)).X(), Servo(currentA: 0.6).X(4)]), "power.bec");
        issue.Severity.Should().Be(Severity.Fail);
        issue.Message.Should().Contain("2.4").And.Contain("2");
    }

    [Fact]
    public void Bec_missing_rail_fails() =>
        Rule(CompatibilityChecker.Check([Fc(becs: Bec5()).X(), Servo(PowerInput.Bec6V).X()]), "power.bec").Severity.Should().Be(Severity.Fail);

    [Fact]
    public void Bec_rail_from_esc_counts_too() =>
        Rule(CompatibilityChecker.Check([Fc().X(), Esc(becs: new BecOutput(6, 5)).X(), Servo(PowerInput.Bec6V).X(2)]), "power.bec").Severity.Should().Be(Severity.Ok);

    [Fact]
    public void Bec_load_above_largest_single_rail_but_within_sum_is_warn()
    {
        // FC 5 V / 2 A and ESC 5 V / 3 A are separate rails; a 4.5 A load fits neither alone.
        var issue = Rule(CompatibilityChecker.Check([Fc(becs: Bec5(2)).X(), Esc(becs: Bec5(3)).X(), Servo(currentA: 1.5).X(3)]), "power.bec");

        issue.Severity.Should().Be(Severity.Warn);
        issue.Message.Should().Contain("4.5").And.Contain("3");
    }

    [Fact]
    public void Bec_load_above_sum_of_rails_fails() =>
        Rule(CompatibilityChecker.Check([Fc(becs: Bec5(2)).X(), Esc(becs: Bec5(3)).X(), Servo(currentA: 2).X(3)]), "power.bec").Severity.Should().Be(Severity.Fail);

    [Fact]
    public void Bec_unknown_current_is_unknown() =>
        Rule(CompatibilityChecker.Check([Fc(becs: Bec5()).X(), Servo(currentA: null).X()]), "power.bec").Severity.Should().Be(Severity.Unknown);

    [Fact]
    public void Bec_fail_does_not_ask_for_missing_fields_of_another_rail()
    {
        var issue = Rule(CompatibilityChecker.Check([Fc(becs: Bec5()).X(), Servo(currentA: null).X(), Servo(PowerInput.Bec6V).X()]), "power.bec");

        issue.Severity.Should().Be(Severity.Fail);
        issue.MissingFields.Should().BeNull();
    }

    // uart.count
    [Fact]
    public void Uart_peripherals_fit() =>
        Rule(CompatibilityChecker.Check([Fc(uarts: 6).X(), Gps().X(), Rx().X(), Vtx().X()]), "uart.count").Severity.Should().Be(Severity.Ok);

    [Fact]
    public void Uart_peripherals_exceed()
    {
        var issue = Rule(CompatibilityChecker.Check([Fc(uarts: 2).X(), Gps().X(), Rx().X(), Vtx().X()]), "uart.count");
        issue.Severity.Should().Be(Severity.Fail);
        issue.Message.Should().Contain("3").And.Contain("2");
    }

    [Fact]
    public void Uart_count_unknown_is_unknown() =>
        Rule(CompatibilityChecker.Check([Fc(uarts: null).X(), Gps().X()]), "uart.count").Severity.Should().Be(Severity.Unknown);

    // protocol.*
    [Fact]
    public void Protocol_rx_fc_shared_protocol_ok() =>
        Rule(CompatibilityChecker.Check([Fc().X(), Rx(["CRSF"]).X()]), "protocol.rx-fc").Severity.Should().Be(Severity.Ok);

    [Fact]
    public void Protocol_rx_fc_no_shared_fails() =>
        Rule(CompatibilityChecker.Check([Fc(protocols: ["SBUS"]).X(), Rx(["CRSF"]).X()]), "protocol.rx-fc").Severity.Should().Be(Severity.Fail);

    [Fact]
    public void Protocol_rx_fc_unknown_when_rx_lists_none() =>
        Rule(CompatibilityChecker.Check([Fc().X(), Rx([]).X()]), "protocol.rx-fc").Severity.Should().Be(Severity.Unknown);

    [Theory]
    [InlineData("UBX", "UBLOX")]
    [InlineData("u-blox", "UBLOX")]
    [InlineData("Crossfire", "CRSF")]
    [InlineData("S.BUS", "SBUS")]
    [InlineData("Smart Audio", "SmartAudio")]
    [InlineData("ExpressLRS", "ELRS")]
    public void Protocol_synonyms_match_canonical_names(string synonym, string canonical) =>
        new Component { Id = "x", Name = "X", Type = ComponentType.Other, Protocols = [synonym] }
            .HasProtocol(canonical).Should().BeTrue();

    [Fact]
    public void Protocol_gps_fc_ok_with_synonym() =>
        Rule(CompatibilityChecker.Check([Fc(protocols: ["UBLOX"]).X(), Gps(["UBX", "NMEA"]).X()]), "protocol.gps-fc").Severity.Should().Be(Severity.Ok);

    [Fact]
    public void Protocol_gps_fc_ok_and_fail()
    {
        Rule(CompatibilityChecker.Check([Fc().X(), Gps(["UBLOX"]).X()]), "protocol.gps-fc").Severity.Should().Be(Severity.Ok);
        Rule(CompatibilityChecker.Check([Fc(protocols: ["CRSF"]).X(), Gps(["UBLOX"]).X()]), "protocol.gps-fc").Severity.Should().Be(Severity.Fail);
    }

    [Fact]
    public void Protocol_esc_fc_ok_and_fail()
    {
        Rule(CompatibilityChecker.Check([Fc().X(), Esc(["PWM"]).X()]), "protocol.esc-fc").Severity.Should().Be(Severity.Ok);
        Rule(CompatibilityChecker.Check([Fc(protocols: ["DShot"]).X(), Esc(["PWM"]).X()]), "protocol.esc-fc").Severity.Should().Be(Severity.Fail);
    }

    // outputs.*
    [Fact]
    public void Servo_outputs_sufficient_ok() =>
        Rule(CompatibilityChecker.Check([Fc(servoOutputs: 4).X(), Servo().X(4)]), "outputs.servo").Severity.Should().Be(Severity.Ok);

    [Fact]
    public void Servo_outputs_insufficient_fails() =>
        Rule(CompatibilityChecker.Check([Fc(servoOutputs: 4).X(), Servo().X(5)]), "outputs.servo").Severity.Should().Be(Severity.Fail);

    [Fact]
    public void Motor_outputs_unknown_is_unknown() =>
        Rule(CompatibilityChecker.Check([Fc(motorOutputs: null).X(), Motor().X()]), "outputs.motor").Severity.Should().Be(Severity.Unknown);

    [Fact]
    public void Motor_outputs_fail_when_two_motors_one_output() =>
        Rule(CompatibilityChecker.Check([Fc(motorOutputs: 1).X(), Motor().X(2)]), "outputs.motor").Severity.Should().Be(Severity.Fail);

    // video.system
    [Fact]
    public void Video_system_match_ok() =>
        Rule(CompatibilityChecker.Check([Camera(VideoSystem.Analog).X(), Vtx(VideoSystem.Analog).X()]), "video.system").Severity.Should().Be(Severity.Ok);

    [Fact]
    public void Video_system_mismatch_fails() =>
        Rule(CompatibilityChecker.Check([Camera(VideoSystem.Analog).X(), Vtx(VideoSystem.DigitalHd).X()]), "video.system").Severity.Should().Be(Severity.Fail);

    [Fact]
    public void Video_rule_absent_without_camera() =>
        CompatibilityChecker.Check([Vtx().X()]).Should().NotContain(i => i.Rule == "video.system");

    // weight.mtow
    [Fact]
    public void Mtow_within_limit_ok() =>
        Rule(CompatibilityChecker.Check([Airframe(mtow: 1100, weight: 500).X(), Battery(weight: 400).X(), Fc().X()]), "weight.mtow").Severity.Should().Be(Severity.Ok);

    [Fact]
    public void Mtow_exceeded_fails()
    {
        var issue = Rule(CompatibilityChecker.Check([Airframe(mtow: 1100, weight: 500).X(), Battery(weight: 700).X()]), "weight.mtow");
        issue.Severity.Should().Be(Severity.Fail);
        issue.Message.Should().Contain("1200").And.Contain("1100");
    }

    [Fact]
    public void Mtow_unknown_when_a_part_has_no_weight() =>
        Rule(CompatibilityChecker.Check([Airframe().X(), new Component { Id = "x", Name = "X", Type = ComponentType.Other }.X()]), "weight.mtow").Severity.Should().Be(Severity.Unknown);

    [Fact]
    public void Mtow_unknown_without_airframe_weight_limit() =>
        Rule(CompatibilityChecker.Check([Airframe(mtow: null).X(), Battery().X()]), "weight.mtow").Severity.Should().Be(Severity.Unknown);

    [Fact]
    public void Empty_parts_give_no_issues() => CompatibilityChecker.Check([]).Should().BeEmpty();

    // missing fields of Unknown verdicts
    [Fact]
    public void Unknown_battery_direct_names_the_part_and_the_cell_fields_that_are_empty()
    {
        var issue = Rule(CompatibilityChecker.Check([Fc(cellsMin: null, cellsMax: 6).X(), Battery(4).X()]), "power.battery-direct");

        issue.MissingFields.Should().BeEquivalentTo([new MissingField("fc", "cellsMin")]);
    }

    [Fact]
    public void Unknown_uart_count_names_the_controller_field() =>
        Rule(CompatibilityChecker.Check([Fc(uarts: null).X(), Gps().X()]), "uart.count")
            .MissingFields.Should().BeEquivalentTo([new MissingField("fc", "uartCount")]);

    [Fact]
    public void Unknown_protocols_name_every_part_that_has_none() =>
        Rule(CompatibilityChecker.Check([Fc().X(), Rx([]).X()]), "protocol.rx-fc")
            .MissingFields.Should().BeEquivalentTo([new MissingField("rx", "protocols")]);

    [Fact]
    public void Unknown_output_count_names_servoOutputs_or_motorOutputs()
    {
        Rule(CompatibilityChecker.Check([Fc(motorOutputs: null).X(), Motor().X()]), "outputs.motor")
            .MissingFields.Should().BeEquivalentTo([new MissingField("fc", "motorOutputs")]);
    }

    [Fact]
    public void Unknown_bec_load_names_the_parts_without_a_current_draw() =>
        Rule(CompatibilityChecker.Check([Fc(becs: Bec5()).X(), Servo(currentA: null).X()]), "power.bec")
            .MissingFields.Should().BeEquivalentTo([new MissingField("servo", "currentDrawA")]);

    [Fact]
    public void Unknown_weight_names_the_airframe_limit_or_the_parts_without_weight()
    {
        Rule(CompatibilityChecker.Check([Airframe(mtow: null).X(), Battery().X()]), "weight.mtow")
            .MissingFields.Should().BeEquivalentTo([new MissingField("wing", "maxTakeoffWeightG")]);
        Rule(CompatibilityChecker.Check([Airframe().X(), new Component { Id = "x", Name = "X", Type = ComponentType.Other }.X()]), "weight.mtow")
            .MissingFields.Should().BeEquivalentTo([new MissingField("x", "weightGrams")]);
    }

    [Fact]
    public void A_verdict_that_is_not_unknown_has_no_missing_fields() =>
        CompatibilityChecker.Check([Fc().X(), Battery(4).X()]).Should().OnlyContain(i => i.MissingFields == null);

    [Fact]
    public void Missing_fields_are_written_in_the_tool_result_only_when_there_are_some()
    {
        var unknown = System.Text.Json.JsonSerializer.Serialize(Rule(CompatibilityChecker.Check([Fc(uarts: null).X(), Gps().X()]), "uart.count"));
        var ok = System.Text.Json.JsonSerializer.Serialize(Rule(CompatibilityChecker.Check([Fc().X(), Gps().X()]), "uart.count"));

        unknown.Should().Contain("\"MissingFields\":[{\"ComponentId\":\"fc\",\"Field\":\"uartCount\"}]");
        ok.Should().NotContain("MissingFields");
    }
}
