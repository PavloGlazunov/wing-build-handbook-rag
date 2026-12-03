using System.Globalization;
using FluentAssertions;
using WingBuildHandbook.Core.Catalog;
using WingBuildHandbook.Core.Extraction;
using WingBuildHandbook.Domain.Catalog;
using WingBuildHandbook.Domain.Compatibility;
using static WingBuildHandbook.Tests.Compatibility.TestComponents;

namespace WingBuildHandbook.Tests.Compatibility;

public class PlatformRulesTests
{
    private static CompatibilityIssue Rule(IReadOnlyList<CompatibilityIssue> issues, string rule) =>
        issues.Should().ContainSingle(i => i.Rule == rule).Subject;

    [Fact]
    public void Unspecified_platform_adds_no_platform_rules()
    {
        CompatibilityChecker.Check([Fc().X()]).Should().NotContain(i => i.Rule.StartsWith("platform."));
    }

    [Theory]
    [InlineData(2, 2, Severity.Ok)]      // two servo outputs for two elevons
    [InlineData(0, 4, Severity.Warn)]    // quad board: servos must run on motor outputs
    [InlineData(1, 1, Severity.Fail)]    // 2 outputs < 1 motor + 2 servos
    public void Flying_wing_needs_a_motor_and_two_servo_outputs(int servo, int motor, Severity expected)
    {
        var issues = CompatibilityChecker.Check([Fc(servoOutputs: servo, motorOutputs: motor).X()], Platform.FlyingWing);

        Rule(issues, "platform.outputs").Severity.Should().Be(expected);
    }

    [Fact]
    public void A_plane_needs_three_servos()
    {
        var issues = CompatibilityChecker.Check([Fc(servoOutputs: 2, motorOutputs: 2).X()], Platform.Plane);

        Rule(issues, "platform.outputs").Severity.Should().Be(Severity.Warn);
    }

    [Fact]
    public void Unknown_outputs_uarts_and_firmware_name_the_missing_fields()
    {
        var issues = CompatibilityChecker.Check([Fc(uarts: null, servoOutputs: null, motorOutputs: null).X()], Platform.FlyingWing);

        Rule(issues, "platform.outputs").MissingFields.Should().BeEquivalentTo([new MissingField("fc", "servoOutputs"), new MissingField("fc", "motorOutputs")]);
        Rule(issues, "platform.uarts").MissingFields.Should().BeEquivalentTo([new MissingField("fc", "uartCount")]);
        Rule(issues, "platform.firmware").Severity.Should().Be(Severity.Unknown);
    }

    [Theory]
    [InlineData(null, 2, "servoOutputs")]   // would be Fail (2 < 3) if the missing count were taken as 0
    [InlineData(null, 4, "servoOutputs")]   // would be Warn "lists 0 servo outputs"
    [InlineData(2, null, "motorOutputs")]
    public void One_unstated_output_count_is_unknown_and_named(int? servo, int? motor, string field)
    {
        var issues = CompatibilityChecker.Check([Fc(servoOutputs: servo, motorOutputs: motor).X()], Platform.FlyingWing);

        var issue = Rule(issues, "platform.outputs");
        issue.Severity.Should().Be(Severity.Unknown);
        issue.MissingFields.Should().BeEquivalentTo([new MissingField("fc", field)]);
    }

    [Fact]
    public void A_separate_bec_board_supplies_the_servos()
    {
        var bec = new Component { Id = "bec", Name = "BEC board", Type = ComponentType.Other, BecOutputs = [new BecOutput(5, 3)] };

        var issues = CompatibilityChecker.Check([Fc().X(), bec.X()], Platform.FlyingWing);

        var issue = Rule(issues, "platform.servo-bec");
        issue.Severity.Should().Be(Severity.Ok);
        issue.ComponentIds.Should().Contain("bec");
    }

    [Fact]
    public void Voltages_are_written_with_a_dot_in_any_culture()
    {
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("uk-UA");
        try
        {
            var issues = CompatibilityChecker.Check([Fc(becs: new BecOutput(5.1, 0.5)).X()], Platform.FlyingWing);

            Rule(issues, "platform.servo-bec").Message.Should().Contain("5.1 V").And.NotContain("5,1");
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Fact]
    public void Firmware_support_is_read_from_features()
    {
        var fc = new Component { Id = "fc", Name = "FC", Type = ComponentType.FlightController, Features = ["iNav target MATEKF405"] };

        Rule(CompatibilityChecker.Check([fc.X()], Platform.FlyingWing), "platform.firmware").Severity.Should().Be(Severity.Ok);
    }

    [Theory]
    [InlineData(5, 3, Severity.Ok)]
    [InlineData(5, 1, Severity.Warn)]    // 1 A for 2 servos at 0.75 A peak each
    [InlineData(12, 3, Severity.Fail)]   // no 5–8.4 V rail
    public void Servo_bec_is_sized_for_the_platform_servos(double volts, double amps, Severity expected)
    {
        var issues = CompatibilityChecker.Check([Fc(becs: new BecOutput(volts, amps)).X()], Platform.FlyingWing);

        Rule(issues, "platform.servo-bec").Severity.Should().Be(expected);
    }

    [Fact]
    public void Listed_servos_leave_the_bec_to_the_power_rule()
    {
        var issues = CompatibilityChecker.Check([Fc(becs: new BecOutput(5, 3)).X(), Servo().X(2)], Platform.FlyingWing);

        issues.Should().NotContain(i => i.Rule == "platform.servo-bec");
        issues.Should().Contain(i => i.Rule == "power.bec");
    }

    [Fact]
    public void Four_in_one_esc_is_a_warning_and_an_undersized_esc_fails()
    {
        var fourInOne = new Component { Id = "esc", Name = "Stack 4in1 45A", Type = ComponentType.Esc };
        Rule(CompatibilityChecker.Check([Fc().X(), fourInOne.X()], Platform.FlyingWing), "platform.esc").Severity.Should().Be(Severity.Warn);

        var small = new Component { Id = "esc", Name = "ESC", Type = ComponentType.Esc, MaxCurrentA = 20 };
        Rule(CompatibilityChecker.Check([Fc().X(), small.X(), Motor().X()], Platform.FlyingWing), "platform.esc").Severity.Should().Be(Severity.Fail);
    }
}
