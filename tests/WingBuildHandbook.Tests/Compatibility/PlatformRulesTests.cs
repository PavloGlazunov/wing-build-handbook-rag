using System.Globalization;
using FluentAssertions;
using WingBuildHandbook.Domain.Catalog;
using WingBuildHandbook.Domain.Compatibility;
using static WingBuildHandbook.Tests.Compatibility.TestComponents;

namespace WingBuildHandbook.Tests.Compatibility;

public class PlatformRulesTests
{
    private static CompatibilityIssue Rule(IReadOnlyList<CompatibilityIssue> issues, string rule) =>
        issues.Should().ContainSingle(i => i.Rule == rule).Subject;

    [Fact]
    public void Check_UnspecifiedPlatform_AddsNoPlatformRules()
    {
        // Arrange
        PartQty[] components = [Fc().X()];

        // Act
        var issues = CompatibilityChecker.Check(components);

        // Assert
        issues.Should().NotContain(i => i.Rule.StartsWith("platform."));
    }

    [Theory]
    [InlineData(2, 2, Severity.Ok)]      // two servo outputs for two elevons
    [InlineData(0, 4, Severity.Warn)]    // quad board: servos must run on motor outputs
    [InlineData(1, 1, Severity.Fail)]    // 2 outputs < 1 motor + 2 servos
    public void Check_FlyingWingOutputCounts_ReturnsSeverityForMotorAndTwoServoOutputs(int servo, int motor, Severity expected)
    {
        // Arrange
        PartQty[] components = [Fc(servoOutputs: servo, motorOutputs: motor).X()];

        // Act
        var issues = CompatibilityChecker.Check(components, Platform.FlyingWing);

        // Assert
        Rule(issues, "platform.outputs").Severity.Should().Be(expected);
    }

    [Fact]
    public void Check_PlaneWithTwoServoOutputs_ReturnsWarn()
    {
        // Arrange
        PartQty[] components = [Fc(servoOutputs: 2, motorOutputs: 2).X()];

        // Act
        var issues = CompatibilityChecker.Check(components, Platform.Plane);

        // Assert
        Rule(issues, "platform.outputs").Severity.Should().Be(Severity.Warn);
    }

    [Fact]
    public void Check_UnknownOutputsUartsAndFirmware_NamesMissingFields()
    {
        // Arrange
        PartQty[] components = [Fc(uarts: null, servoOutputs: null, motorOutputs: null).X()];

        // Act
        var issues = CompatibilityChecker.Check(components, Platform.FlyingWing);

        // Assert
        Rule(issues, "platform.outputs").MissingFields.Should().BeEquivalentTo([new MissingField("fc", "servoOutputs"), new MissingField("fc", "motorOutputs")]);
        Rule(issues, "platform.uarts").MissingFields.Should().BeEquivalentTo([new MissingField("fc", "uartCount")]);
        Rule(issues, "platform.firmware").Severity.Should().Be(Severity.Unknown);
    }

    [Theory]
    [InlineData(null, 2, "servoOutputs")]   // would be Fail (2 < 3) if the missing count were taken as 0
    [InlineData(null, 4, "servoOutputs")]   // would be Warn "lists 0 servo outputs"
    [InlineData(2, null, "motorOutputs")]
    public void Check_OneUnstatedOutputCount_ReturnsUnknownAndNamesField(int? servo, int? motor, string field)
    {
        // Arrange
        PartQty[] components = [Fc(servoOutputs: servo, motorOutputs: motor).X()];

        // Act
        var issues = CompatibilityChecker.Check(components, Platform.FlyingWing);

        // Assert
        var issue = Rule(issues, "platform.outputs");
        issue.Severity.Should().Be(Severity.Unknown);
        issue.MissingFields.Should().BeEquivalentTo([new MissingField("fc", field)]);
    }

    [Fact]
    public void Check_SeparateBecBoard_SuppliesServos()
    {
        // Arrange
        var bec = new Component { Id = "bec", Name = "BEC board", Type = ComponentType.Other, BecOutputs = [new BecOutput(5, 3)] };

        // Act
        var issues = CompatibilityChecker.Check([Fc().X(), bec.X()], Platform.FlyingWing);

        // Assert
        var issue = Rule(issues, "platform.servo-bec");
        issue.Severity.Should().Be(Severity.Ok);
        issue.ComponentIds.Should().Contain("bec");
    }

    [Fact]
    public void Check_AnyCulture_WritesVoltagesWithDot()
    {
        // Arrange
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("uk-UA");
        try
        {
            // Act
            var issues = CompatibilityChecker.Check([Fc(becs: new BecOutput(5.1, 0.5)).X()], Platform.FlyingWing);

            // Assert
            Rule(issues, "platform.servo-bec").Message.Should().Contain("5.1 V").And.NotContain("5,1");
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Fact]
    public void Check_FirmwareFeatureListed_ReturnsOkForFirmwareSupport()
    {
        // Arrange
        var fc = new Component { Id = "fc", Name = "FC", Type = ComponentType.FlightController, Features = ["iNav target MATEKF405"] };

        // Act
        var issues = CompatibilityChecker.Check([fc.X()], Platform.FlyingWing);

        // Assert
        Rule(issues, "platform.firmware").Severity.Should().Be(Severity.Ok);
    }

    [Theory]
    [InlineData(5, 3, Severity.Ok)]
    [InlineData(5, 1, Severity.Warn)]    // 1 A for 2 servos at 0.75 A peak each
    [InlineData(12, 3, Severity.Fail)]   // no 5–8.4 V rail
    public void Check_BecOutputForPlatformServos_ReturnsSeverityForServoBecSizing(double volts, double amps, Severity expected)
    {
        // Arrange
        PartQty[] components = [Fc(becs: new BecOutput(volts, amps)).X()];

        // Act
        var issues = CompatibilityChecker.Check(components, Platform.FlyingWing);

        // Assert
        Rule(issues, "platform.servo-bec").Severity.Should().Be(expected);
    }

    [Fact]
    public void Check_ServosListed_LeavesBecToPowerRule()
    {
        // Arrange
        PartQty[] components = [Fc(becs: new BecOutput(5, 3)).X(), Servo().X(2)];

        // Act
        var issues = CompatibilityChecker.Check(components, Platform.FlyingWing);

        // Assert
        issues.Should().NotContain(i => i.Rule == "platform.servo-bec");
        issues.Should().Contain(i => i.Rule == "power.bec");
    }

    [Fact]
    public void Check_FourInOneEscAndUndersizedEsc_ReturnsWarnAndFail()
    {
        // Arrange
        var fourInOne = new Component { Id = "esc", Name = "Stack 4in1 45A", Type = ComponentType.Esc };
        var small = new Component { Id = "esc", Name = "ESC", Type = ComponentType.Esc, MaxCurrentA = 20 };

        // Act
        var fourInOneIssues = CompatibilityChecker.Check([Fc().X(), fourInOne.X()], Platform.FlyingWing);
        var smallIssues = CompatibilityChecker.Check([Fc().X(), small.X(), Motor().X()], Platform.FlyingWing);

        // Assert
        Rule(fourInOneIssues, "platform.esc").Severity.Should().Be(Severity.Warn);
        Rule(smallIssues, "platform.esc").Severity.Should().Be(Severity.Fail);
    }
}
