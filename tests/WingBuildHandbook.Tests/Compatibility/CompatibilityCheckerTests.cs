using FluentAssertions;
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
    public void Check_FcWithinBatteryCells_ReturnsOkForBatteryDirect()
    {
        // Arrange
        PartQty[] parts = [Fc().X(), Battery(4).X()];

        // Act
        var issues = CompatibilityChecker.Check(parts);

        // Assert
        Rule(issues, "power.battery-direct").Severity.Should().Be(Severity.Ok);
    }

    [Fact]
    public void Check_FcOutsideBatteryCells_ReturnsFailForBatteryDirect()
    {
        // Arrange
        PartQty[] parts = [Fc(cellsMin: 3, cellsMax: 4).X(), Battery(6).X()];

        // Act
        var issues = CompatibilityChecker.Check(parts);

        // Assert
        var issue = Rule(issues, "power.battery-direct");
        issue.Severity.Should().Be(Severity.Fail);
        issue.ComponentIds.Should().Contain("fc");
        issue.Message.Should().Contain("6S");
    }

    [Fact]
    public void Check_FcWithoutCells_ReturnsUnknownForBatteryDirect()
    {
        // Arrange
        PartQty[] parts = [Fc(cellsMin: null, cellsMax: null).X(), Battery(4).X()];

        // Act
        var issues = CompatibilityChecker.Check(parts);

        // Assert
        Rule(issues, "power.battery-direct").Severity.Should().Be(Severity.Unknown);
    }

    [Fact]
    public void Check_NoBattery_OmitsBatteryDirectRule()
    {
        // Arrange
        PartQty[] parts = [Fc().X()];

        // Act
        var issues = CompatibilityChecker.Check(parts);

        // Assert
        issues.Should().NotContain(i => i.Rule == "power.battery-direct");
    }

    // power.bec
    [Fact]
    public void Check_ServosWithinBecCapacity_ReturnsOkForBec()
    {
        // Arrange
        PartQty[] parts = [Fc(becs: Bec5(2)).X(), Servo().X(2)];

        // Act
        var issues = CompatibilityChecker.Check(parts);

        // Assert
        Rule(issues, "power.bec").Severity.Should().Be(Severity.Ok);
    }

    [Fact]
    public void Check_ServosOverBecCapacity_ReturnsFailForBec()
    {
        // Arrange
        PartQty[] parts = [Fc(becs: Bec5(2)).X(), Servo(currentA: 0.6).X(4)];

        // Act
        var issues = CompatibilityChecker.Check(parts);

        // Assert
        var issue = Rule(issues, "power.bec");
        issue.Severity.Should().Be(Severity.Fail);
        issue.Message.Should().Contain("2.4").And.Contain("2");
    }

    [Fact]
    public void Check_MissingBecRail_ReturnsFailForBec()
    {
        // Arrange
        PartQty[] parts = [Fc(becs: Bec5()).X(), Servo(PowerInput.Bec6V).X()];

        // Act
        var issues = CompatibilityChecker.Check(parts);

        // Assert
        Rule(issues, "power.bec").Severity.Should().Be(Severity.Fail);
    }

    [Fact]
    public void Check_BecRailFromEsc_CountsTowardBec()
    {
        // Arrange
        PartQty[] parts = [Fc().X(), Esc(becs: new BecOutput(6, 5)).X(), Servo(PowerInput.Bec6V).X(2)];

        // Act
        var issues = CompatibilityChecker.Check(parts);

        // Assert
        Rule(issues, "power.bec").Severity.Should().Be(Severity.Ok);
    }

    [Fact]
    public void Check_LoadAboveLargestSingleRailButWithinSum_ReturnsWarnForBec()
    {
        // Arrange
        // FC 5 V / 2 A and ESC 5 V / 3 A are separate rails; a 4.5 A load fits neither alone.
        PartQty[] parts = [Fc(becs: Bec5(2)).X(), Esc(becs: Bec5(3)).X(), Servo(currentA: 1.5).X(3)];

        // Act
        var issues = CompatibilityChecker.Check(parts);

        // Assert
        var issue = Rule(issues, "power.bec");
        issue.Severity.Should().Be(Severity.Warn);
        issue.Message.Should().Contain("4.5").And.Contain("3");
    }

    [Fact]
    public void Check_LoadAboveSumOfRails_ReturnsFailForBec()
    {
        // Arrange
        PartQty[] parts = [Fc(becs: Bec5(2)).X(), Esc(becs: Bec5(3)).X(), Servo(currentA: 2).X(3)];

        // Act
        var issues = CompatibilityChecker.Check(parts);

        // Assert
        Rule(issues, "power.bec").Severity.Should().Be(Severity.Fail);
    }

    [Fact]
    public void Check_ServoWithUnknownCurrent_ReturnsUnknownForBec()
    {
        // Arrange
        PartQty[] parts = [Fc(becs: Bec5()).X(), Servo(currentA: null).X()];

        // Act
        var issues = CompatibilityChecker.Check(parts);

        // Assert
        Rule(issues, "power.bec").Severity.Should().Be(Severity.Unknown);
    }

    [Fact]
    public void Check_BecFailWithUnknownCurrentOnOtherRail_HasNoMissingFields()
    {
        // Arrange
        PartQty[] parts = [Fc(becs: Bec5()).X(), Servo(currentA: null).X(), Servo(PowerInput.Bec6V).X()];

        // Act
        var issues = CompatibilityChecker.Check(parts);

        // Assert
        var issue = Rule(issues, "power.bec");
        issue.Severity.Should().Be(Severity.Fail);
        issue.MissingFields.Should().BeNull();
    }

    // uart.count
    [Fact]
    public void Check_PeripheralsFitUarts_ReturnsOkForUartCount()
    {
        // Arrange
        PartQty[] parts = [Fc(uarts: 6).X(), Gps().X(), Rx().X(), Vtx().X()];

        // Act
        var issues = CompatibilityChecker.Check(parts);

        // Assert
        Rule(issues, "uart.count").Severity.Should().Be(Severity.Ok);
    }

    [Fact]
    public void Check_PeripheralsExceedUarts_ReturnsFailForUartCount()
    {
        // Arrange
        PartQty[] parts = [Fc(uarts: 2).X(), Gps().X(), Rx().X(), Vtx().X()];

        // Act
        var issues = CompatibilityChecker.Check(parts);

        // Assert
        var issue = Rule(issues, "uart.count");
        issue.Severity.Should().Be(Severity.Fail);
        issue.Message.Should().Contain("3").And.Contain("2");
    }

    [Fact]
    public void Check_UnknownUartCount_ReturnsUnknownForUartCount()
    {
        // Arrange
        PartQty[] parts = [Fc(uarts: null).X(), Gps().X()];

        // Act
        var issues = CompatibilityChecker.Check(parts);

        // Assert
        Rule(issues, "uart.count").Severity.Should().Be(Severity.Unknown);
    }

    // protocol.*
    [Fact]
    public void Check_RxAndFcShareProtocol_ReturnsOkForRxFcProtocol()
    {
        // Arrange
        PartQty[] parts = [Fc().X(), Rx(["CRSF"]).X()];

        // Act
        var issues = CompatibilityChecker.Check(parts);

        // Assert
        Rule(issues, "protocol.rx-fc").Severity.Should().Be(Severity.Ok);
    }

    [Fact]
    public void Check_RxAndFcShareNoProtocol_ReturnsFailForRxFcProtocol()
    {
        // Arrange
        PartQty[] parts = [Fc(protocols: ["SBUS"]).X(), Rx(["CRSF"]).X()];

        // Act
        var issues = CompatibilityChecker.Check(parts);

        // Assert
        Rule(issues, "protocol.rx-fc").Severity.Should().Be(Severity.Fail);
    }

    [Fact]
    public void Check_RxListsNoProtocols_ReturnsUnknownForRxFcProtocol()
    {
        // Arrange
        PartQty[] parts = [Fc().X(), Rx([]).X()];

        // Act
        var issues = CompatibilityChecker.Check(parts);

        // Assert
        Rule(issues, "protocol.rx-fc").Severity.Should().Be(Severity.Unknown);
    }

    [Theory]
    [InlineData("UBX", "UBLOX")]
    [InlineData("u-blox", "UBLOX")]
    [InlineData("Crossfire", "CRSF")]
    [InlineData("S.BUS", "SBUS")]
    [InlineData("Smart Audio", "SmartAudio")]
    [InlineData("ExpressLRS", "ELRS")]
    public void HasProtocol_Synonym_MatchesCanonicalName(string synonym, string canonical)
    {
        // Arrange
        var component = new Component { Id = "x", Name = "X", Type = ComponentType.Other, Protocols = [synonym] };

        // Act
        var result = component.HasProtocol(canonical);

        // Assert
        result.Should().BeTrue();
    }

    [Fact]
    public void Check_GpsProtocolSynonym_ReturnsOkForGpsFcProtocol()
    {
        // Arrange
        PartQty[] parts = [Fc(protocols: ["UBLOX"]).X(), Gps(["UBX", "NMEA"]).X()];

        // Act
        var issues = CompatibilityChecker.Check(parts);

        // Assert
        Rule(issues, "protocol.gps-fc").Severity.Should().Be(Severity.Ok);
    }

    [Fact]
    public void Check_GpsProtocolSharedOrNot_ReturnsOkAndFailForGpsFcProtocol()
    {
        // Arrange
        PartQty[] sharedParts = [Fc().X(), Gps(["UBLOX"]).X()];
        PartQty[] notSharedParts = [Fc(protocols: ["CRSF"]).X(), Gps(["UBLOX"]).X()];

        // Act
        var shared = CompatibilityChecker.Check(sharedParts);
        var notShared = CompatibilityChecker.Check(notSharedParts);

        // Assert
        Rule(shared, "protocol.gps-fc").Severity.Should().Be(Severity.Ok);
        Rule(notShared, "protocol.gps-fc").Severity.Should().Be(Severity.Fail);
    }

    [Fact]
    public void Check_EscProtocolSharedOrNot_ReturnsOkAndFailForEscFcProtocol()
    {
        // Arrange
        PartQty[] sharedParts = [Fc().X(), Esc(["PWM"]).X()];
        PartQty[] notSharedParts = [Fc(protocols: ["DShot"]).X(), Esc(["PWM"]).X()];

        // Act
        var shared = CompatibilityChecker.Check(sharedParts);
        var notShared = CompatibilityChecker.Check(notSharedParts);

        // Assert
        Rule(shared, "protocol.esc-fc").Severity.Should().Be(Severity.Ok);
        Rule(notShared, "protocol.esc-fc").Severity.Should().Be(Severity.Fail);
    }

    // outputs.*
    [Fact]
    public void Check_EnoughServoOutputs_ReturnsOkForServoOutputs()
    {
        // Arrange
        PartQty[] parts = [Fc(servoOutputs: 4).X(), Servo().X(4)];

        // Act
        var issues = CompatibilityChecker.Check(parts);

        // Assert
        Rule(issues, "outputs.servo").Severity.Should().Be(Severity.Ok);
    }

    [Fact]
    public void Check_TooFewServoOutputs_ReturnsFailForServoOutputs()
    {
        // Arrange
        PartQty[] parts = [Fc(servoOutputs: 4).X(), Servo().X(5)];

        // Act
        var issues = CompatibilityChecker.Check(parts);

        // Assert
        Rule(issues, "outputs.servo").Severity.Should().Be(Severity.Fail);
    }

    [Fact]
    public void Check_UnknownMotorOutputs_ReturnsUnknownForMotorOutputs()
    {
        // Arrange
        PartQty[] parts = [Fc(motorOutputs: null).X(), Motor().X()];

        // Act
        var issues = CompatibilityChecker.Check(parts);

        // Assert
        Rule(issues, "outputs.motor").Severity.Should().Be(Severity.Unknown);
    }

    [Fact]
    public void Check_TwoMotorsOneOutput_ReturnsFailForMotorOutputs()
    {
        // Arrange
        PartQty[] parts = [Fc(motorOutputs: 1).X(), Motor().X(2)];

        // Act
        var issues = CompatibilityChecker.Check(parts);

        // Assert
        Rule(issues, "outputs.motor").Severity.Should().Be(Severity.Fail);
    }

    // video.system
    [Fact]
    public void Check_CameraMatchesVtxSystem_ReturnsOkForVideoSystem()
    {
        // Arrange
        PartQty[] parts = [Camera(VideoSystem.Analog).X(), Vtx(VideoSystem.Analog).X()];

        // Act
        var issues = CompatibilityChecker.Check(parts);

        // Assert
        Rule(issues, "video.system").Severity.Should().Be(Severity.Ok);
    }

    [Fact]
    public void Check_CameraMismatchesVtxSystem_ReturnsFailForVideoSystem()
    {
        // Arrange
        PartQty[] parts = [Camera(VideoSystem.Analog).X(), Vtx(VideoSystem.DigitalHd).X()];

        // Act
        var issues = CompatibilityChecker.Check(parts);

        // Assert
        Rule(issues, "video.system").Severity.Should().Be(Severity.Fail);
    }

    [Fact]
    public void Check_NoCamera_OmitsVideoSystemRule()
    {
        // Arrange
        PartQty[] parts = [Vtx().X()];

        // Act
        var issues = CompatibilityChecker.Check(parts);

        // Assert
        issues.Should().NotContain(i => i.Rule == "video.system");
    }

    // weight.mtow
    [Fact]
    public void Check_WeightWithinMtow_ReturnsOkForMtow()
    {
        // Arrange
        PartQty[] parts = [Airframe(mtow: 1100, weight: 500).X(), Battery(weight: 400).X(), Fc().X()];

        // Act
        var issues = CompatibilityChecker.Check(parts);

        // Assert
        Rule(issues, "weight.mtow").Severity.Should().Be(Severity.Ok);
    }

    [Fact]
    public void Check_WeightAboveMtow_ReturnsFailForMtow()
    {
        // Arrange
        PartQty[] parts = [Airframe(mtow: 1100, weight: 500).X(), Battery(weight: 700).X()];

        // Act
        var issues = CompatibilityChecker.Check(parts);

        // Assert
        var issue = Rule(issues, "weight.mtow");
        issue.Severity.Should().Be(Severity.Fail);
        issue.Message.Should().Contain("1200").And.Contain("1100");
    }

    [Fact]
    public void Check_PartWithoutWeight_ReturnsUnknownForMtow()
    {
        // Arrange
        PartQty[] parts = [Airframe().X(), new Component { Id = "x", Name = "X", Type = ComponentType.Other }.X()];

        // Act
        var issues = CompatibilityChecker.Check(parts);

        // Assert
        Rule(issues, "weight.mtow").Severity.Should().Be(Severity.Unknown);
    }

    [Fact]
    public void Check_AirframeWithoutWeightLimit_ReturnsUnknownForMtow()
    {
        // Arrange
        PartQty[] parts = [Airframe(mtow: null).X(), Battery().X()];

        // Act
        var issues = CompatibilityChecker.Check(parts);

        // Assert
        Rule(issues, "weight.mtow").Severity.Should().Be(Severity.Unknown);
    }

    [Fact]
    public void Check_EmptyParts_ReturnsNoIssues()
    {
        // Arrange
        PartQty[] parts = [];

        // Act
        var issues = CompatibilityChecker.Check(parts);

        // Assert
        issues.Should().BeEmpty();
    }

    // missing fields of Unknown verdicts
    [Fact]
    public void Check_UnknownBatteryDirect_NamesPartAndEmptyCellFields()
    {
        // Arrange
        PartQty[] parts = [Fc(cellsMin: null, cellsMax: 6).X(), Battery(4).X()];

        // Act
        var issues = CompatibilityChecker.Check(parts);

        // Assert
        var issue = Rule(issues, "power.battery-direct");
        issue.MissingFields.Should().BeEquivalentTo([new MissingField("fc", "cellsMin")]);
    }

    [Fact]
    public void Check_UnknownUartCount_NamesControllerField()
    {
        // Arrange
        PartQty[] parts = [Fc(uarts: null).X(), Gps().X()];

        // Act
        var issues = CompatibilityChecker.Check(parts);

        // Assert
        Rule(issues, "uart.count")
            .MissingFields.Should().BeEquivalentTo([new MissingField("fc", "uartCount")]);
    }

    [Fact]
    public void Check_UnknownProtocols_NamesEveryPartThatHasNone()
    {
        // Arrange
        PartQty[] parts = [Fc().X(), Rx([]).X()];

        // Act
        var issues = CompatibilityChecker.Check(parts);

        // Assert
        Rule(issues, "protocol.rx-fc")
            .MissingFields.Should().BeEquivalentTo([new MissingField("rx", "protocols")]);
    }

    [Fact]
    public void Check_UnknownOutputCount_NamesMissingOutputField()
    {
        // Arrange
        PartQty[] parts = [Fc(motorOutputs: null).X(), Motor().X()];

        // Act
        var issues = CompatibilityChecker.Check(parts);

        // Assert
        Rule(issues, "outputs.motor")
            .MissingFields.Should().BeEquivalentTo([new MissingField("fc", "motorOutputs")]);
    }

    [Fact]
    public void Check_UnknownBecLoad_NamesPartsWithoutCurrentDraw()
    {
        // Arrange
        PartQty[] parts = [Fc(becs: Bec5()).X(), Servo(currentA: null).X()];

        // Act
        var issues = CompatibilityChecker.Check(parts);

        // Assert
        Rule(issues, "power.bec")
            .MissingFields.Should().BeEquivalentTo([new MissingField("servo", "currentDrawA")]);
    }

    [Fact]
    public void Check_UnknownWeight_NamesAirframeLimitOrPartsWithoutWeight()
    {
        // Arrange
        PartQty[] noLimitParts = [Airframe(mtow: null).X(), Battery().X()];
        PartQty[] noWeightParts = [Airframe().X(), new Component { Id = "x", Name = "X", Type = ComponentType.Other }.X()];

        // Act
        var noLimit = CompatibilityChecker.Check(noLimitParts);
        var noWeight = CompatibilityChecker.Check(noWeightParts);

        // Assert
        Rule(noLimit, "weight.mtow")
            .MissingFields.Should().BeEquivalentTo([new MissingField("wing", "maxTakeoffWeightG")]);
        Rule(noWeight, "weight.mtow")
            .MissingFields.Should().BeEquivalentTo([new MissingField("x", "weightGrams")]);
    }

    [Fact]
    public void Check_VerdictNotUnknown_HasNoMissingFields()
    {
        // Arrange
        PartQty[] parts = [Fc().X(), Battery(4).X()];

        // Act
        var issues = CompatibilityChecker.Check(parts);

        // Assert
        issues.Should().OnlyContain(i => i.MissingFields == null);
    }

    [Fact]
    public void Check_UnknownAndOkVerdicts_SerializeMissingFieldsOnlyWhenPresent()
    {
        // Arrange
        PartQty[] unknownParts = [Fc(uarts: null).X(), Gps().X()];
        PartQty[] okParts = [Fc().X(), Gps().X()];

        // Act
        var unknown = System.Text.Json.JsonSerializer.Serialize(Rule(CompatibilityChecker.Check(unknownParts), "uart.count"));
        var ok = System.Text.Json.JsonSerializer.Serialize(Rule(CompatibilityChecker.Check(okParts), "uart.count"));

        // Assert
        unknown.Should().Contain("\"MissingFields\":[{\"ComponentId\":\"fc\",\"Field\":\"uartCount\"}]");
        ok.Should().NotContain("MissingFields");
    }
}
