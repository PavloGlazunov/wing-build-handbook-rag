using FluentAssertions;
using WingBuildHandbook.Domain.Catalog;
using WingBuildHandbook.Domain.Compatibility;
using WingBuildHandbook.Domain.Targets;

namespace WingBuildHandbook.Tests.Targets;

public class TargetCrossCheckTests
{
    [Fact]
    public void Run_MatchingBoard_AllFiveMatch()
    {
        // Arrange
        var component = Board(uartCount: 6, servoOutputs: 2, pinout: new Pinout(true, [.. UartPads(1, 2, 3, 4, 5, 6), .. I2cPads("I2C1"), .. ServoPads()]));
        var target = Target(uarts: [1, 2, 3, 4, 5, 6], i2c: [1], timers: [new("TIM8", "CH4", "TIM_USE_MC_MOTOR", "S1"), new("TIM1", "CH3N", "TIM_USE_MC_MOTOR", "S2")], maxPwm: 11);

        // Act
        var findings = TargetCrossCheck.Run(component, target);

        // Assert
        findings.Select(f => f.Check).Should().Equal("uart.count", "uart.pads", "i2c.buses", "pwm.timers", "pwm.count");
        findings.Should().OnlyContain(f => f.Verdict == TargetVerdict.Match);
    }

    [Fact]
    public void Run_NullUartCountAndNullPinout_ReturnsUnknownWithMissingFields()
    {
        // Arrange
        var component = Board(uartCount: null, servoOutputs: null, pinout: null);
        var target = Target(uarts: [1, 2], i2c: [1], timers: [], maxPwm: null);

        // Act
        var findings = TargetCrossCheck.Run(component, target);

        // Assert
        findings.Should().HaveCount(5).And.OnlyContain(f => f.Verdict == TargetVerdict.Unknown);
        findings.Single(f => f.Check == "uart.count").MissingFields.Should().BeEquivalentTo([new MissingField("test-fc", "uartCount")]);
        findings.Single(f => f.Check == "uart.pads").MissingFields.Should().BeEquivalentTo([new MissingField("test-fc", "pinout")]);
    }

    [Fact]
    public void Run_UartCountDiffers_Mismatch()
    {
        // Arrange
        var component = Board(uartCount: 5, servoOutputs: null, pinout: null);
        var target = Target(uarts: [1, 2, 3, 4, 5, 6], i2c: [], timers: [], maxPwm: null);

        // Act
        var findings = TargetCrossCheck.Run(component, target);

        // Assert
        var finding = findings.Single(f => f.Check == "uart.count");
        finding.Verdict.Should().Be(TargetVerdict.Mismatch);
        finding.Detail.Should().Contain("5").And.Contain("6");
    }

    [Fact]
    public void Run_PadGroupMissingFromTarget_MismatchNamesUart5()
    {
        // Arrange
        var component = Board(uartCount: 6, servoOutputs: null, pinout: new Pinout(true, UartPads(1, 2, 3, 4, 5, 6)));
        var target = Target(uarts: [1, 2, 3, 4, 6], i2c: [], timers: [], maxPwm: null);

        // Act
        var findings = TargetCrossCheck.Run(component, target);

        // Assert
        var finding = findings.Single(f => f.Check == "uart.pads");
        finding.Verdict.Should().Be(TargetVerdict.Mismatch);
        finding.Detail.Should().Contain("UART5");
    }

    [Fact]
    public void Run_I2cPadsWithoutBusNumber_Unknown()
    {
        // Arrange
        var component = Board(uartCount: null, servoOutputs: null, pinout: new Pinout(true, I2cPads("I2C")));
        var target = Target(uarts: [], i2c: [1], timers: [], maxPwm: null);

        // Act
        var findings = TargetCrossCheck.Run(component, target);

        // Assert
        findings.Single(f => f.Check == "i2c.buses").Verdict.Should().Be(TargetVerdict.Unknown);
    }

    [Fact]
    public void Run_I2cBusMissingFromTarget_Mismatch()
    {
        // Arrange
        var component = Board(uartCount: null, servoOutputs: null, pinout: new Pinout(true, I2cPads("I2C2")));
        var target = Target(uarts: [], i2c: [1], timers: [], maxPwm: null);

        // Act
        var findings = TargetCrossCheck.Run(component, target);

        // Assert
        var finding = findings.Single(f => f.Check == "i2c.buses");
        finding.Verdict.Should().Be(TargetVerdict.Mismatch);
        finding.Detail.Should().Contain("I2C2").And.Contain("I2C1");
    }

    [Fact]
    public void Run_ChannelDiffersByNSuffix_PwmTimersMismatch()
    {
        // Arrange
        var component = Board(uartCount: null, servoOutputs: null, pinout: new Pinout(true, [new("S2", PinFunction.Pwm, Note: "TIM1_CH3")]));
        var target = Target(uarts: [], i2c: [], timers: [new("TIM1", "CH3N", "TIM_USE_MC_MOTOR", "S2")], maxPwm: null);

        // Act
        var findings = TargetCrossCheck.Run(component, target);

        // Assert
        var finding = findings.Single(f => f.Check == "pwm.timers");
        finding.Verdict.Should().Be(TargetVerdict.Mismatch);
        finding.Detail.Should().Contain("S2").And.Contain("TIM1_CH3N");
    }

    [Fact]
    public void Run_PadWithoutTargetOutputAndOutputWithoutPad_BothListed()
    {
        // Arrange
        var component = Board(uartCount: null, servoOutputs: null, pinout: new Pinout(true, [new("S1", PinFunction.Pwm, Note: "TIM8_CH4")]));
        var target = Target(uarts: [], i2c: [], timers: [new("TIM1", "CH1", "TIM_USE_MC_MOTOR", "S3")], maxPwm: null);

        // Act
        var findings = TargetCrossCheck.Run(component, target);

        // Assert
        var finding = findings.Single(f => f.Check == "pwm.timers");
        finding.Verdict.Should().Be(TargetVerdict.Mismatch);
        finding.Detail.Should().Contain("S1").And.Contain("S3");
    }

    [Fact]
    public void Run_PadWithoutTimerNote_TargetOutputNotReportedAsPadless()
    {
        // Arrange
        var component = Board(uartCount: null, servoOutputs: null, pinout: new Pinout(true, [new("S1", PinFunction.Pwm, Note: "TIM8_CH4"), new("S2", PinFunction.Pwm, Note: "")]));
        var target = Target(uarts: [], i2c: [], timers: [new("TIM8", "CH4", "TIM_USE_MC_MOTOR", "S1"), new("TIM1", "CH3", "TIM_USE_MC_MOTOR", "S2")], maxPwm: null);

        // Act
        var findings = TargetCrossCheck.Run(component, target);

        // Assert
        findings.Single(f => f.Check == "pwm.timers").Verdict.Should().Be(TargetVerdict.Match);
    }

    [Fact]
    public void Run_NoPwmPadWithTimerNote_PwmTimersUnknown()
    {
        // Arrange
        var component = Board(uartCount: null, servoOutputs: null, pinout: new Pinout(true, [new("S1", PinFunction.Pwm)]));
        var target = Target(uarts: [], i2c: [], timers: [], maxPwm: null);

        // Act
        var findings = TargetCrossCheck.Run(component, target);

        // Assert
        findings.Single(f => f.Check == "pwm.timers").Verdict.Should().Be(TargetVerdict.Unknown);
    }

    [Fact]
    public void Run_LedPadAndLedTimer_AreIgnored()
    {
        // Arrange
        var component = Board(uartCount: null, servoOutputs: null, pinout: new Pinout(true, [new("S1", PinFunction.Pwm, Note: "TIM8_CH4"), new("LED", PinFunction.Pwm, Note: "TIM3_CH4")]));
        var target = Target(uarts: [], i2c: [], timers: [new("TIM8", "CH4", "TIM_USE_MC_MOTOR", "S1"), new("TIM3", "CH4", "TIM_USE_LED", null)], maxPwm: null);

        // Act
        var findings = TargetCrossCheck.Run(component, target);

        // Assert
        findings.Single(f => f.Check == "pwm.timers").Verdict.Should().Be(TargetVerdict.Match);
    }

    [Fact]
    public void Run_EqualSPadAndOutputCountsDespiteServoOutputsAboveMax_MatchWithInfoSentence()
    {
        // Arrange
        var component = Board(uartCount: null, servoOutputs: 12, pinout: new Pinout(true, [.. SPads(11), new("LED", PinFunction.Pwm)]));
        var target = Target(uarts: [], i2c: [], timers: [.. SOutputs(11), new("TIM3", "CH4", "TIM_USE_LED", null)], maxPwm: 11);

        // Act
        var findings = TargetCrossCheck.Run(component, target);

        // Assert
        var finding = findings.Single(f => f.Check == "pwm.count");
        finding.Verdict.Should().Be(TargetVerdict.Match);
        finding.Detail.Should().Contain("11 S pads").And.Contain("11 S outputs");
        finding.Detail.Should().Contain("Info only: catalog servoOutputs 12, iNav MAX_PWM_OUTPUT_PORTS 11; the catalog may count outputs iNav does not drive.");
    }

    [Fact]
    public void Run_DifferentSPadAndOutputCounts_Mismatch()
    {
        // Arrange
        var component = Board(uartCount: null, servoOutputs: 8, pinout: new Pinout(true, SPads(8)));
        var target = Target(uarts: [], i2c: [], timers: SOutputs(7), maxPwm: 11);

        // Act
        var findings = TargetCrossCheck.Run(component, target);

        // Assert
        var finding = findings.Single(f => f.Check == "pwm.count");
        finding.Verdict.Should().Be(TargetVerdict.Mismatch);
        finding.Detail.Should().Contain("8 S pads").And.Contain("7 S outputs");
    }

    [Fact]
    public void Run_NullPinout_PwmCountUnknownWithPinoutMissingField()
    {
        // Arrange
        var component = Board(uartCount: null, servoOutputs: 12, pinout: null);
        var target = Target(uarts: [], i2c: [], timers: SOutputs(11), maxPwm: 11);

        // Act
        var findings = TargetCrossCheck.Run(component, target);

        // Assert
        var finding = findings.Single(f => f.Check == "pwm.count");
        finding.Verdict.Should().Be(TargetVerdict.Unknown);
        finding.MissingFields.Should().BeEquivalentTo([new MissingField("test-fc", "pinout")]);
    }

    [Fact]
    public void Run_NoSLabelledTargetOutput_PwmCountUnknownWithoutMissingFields()
    {
        // Arrange
        var component = Board(uartCount: null, servoOutputs: 8, pinout: new Pinout(true, SPads(8)));
        var target = Target(uarts: [], i2c: [], timers: [new("TIM3", "CH4", "TIM_USE_LED", null)], maxPwm: 11);

        // Act
        var findings = TargetCrossCheck.Run(component, target);

        // Assert
        var finding = findings.Single(f => f.Check == "pwm.count");
        finding.Verdict.Should().Be(TargetVerdict.Unknown);
        finding.MissingFields.Should().BeNull();
        finding.Detail.Should().Contain("target");
    }

    [Fact]
    public void Run_NoSPadInPinout_PwmCountUnknown()
    {
        // Arrange
        var component = Board(uartCount: null, servoOutputs: 8, pinout: new Pinout(true, UartPads(1)));
        var target = Target(uarts: [], i2c: [], timers: SOutputs(8), maxPwm: 8);

        // Act
        var findings = TargetCrossCheck.Run(component, target);

        // Assert
        var finding = findings.Single(f => f.Check == "pwm.count");
        finding.Verdict.Should().Be(TargetVerdict.Unknown);
        finding.MissingFields.Should().BeEquivalentTo([new MissingField("test-fc", "pinout")]);
    }

    internal static Component Board(int? uartCount, int? servoOutputs, Pinout? pinout) => new()
    {
        Id = "test-fc",
        Name = "Test FC",
        Type = ComponentType.FlightController,
        UartCount = uartCount,
        ServoOutputs = servoOutputs,
        Pinout = pinout,
    };

    internal static TargetDefinition Target(int[] uarts, int[] i2c, TimerOutput[] timers, int? maxPwm, bool conditionals = false) =>
        new("TESTTARGET", uarts.ToHashSet(), i2c.ToHashSet(), timers, maxPwm, conditionals);

    private static PinoutPad[] UartPads(params int[] numbers) =>
        [.. numbers.SelectMany(n => new[]
        {
            new PinoutPad($"Tx{n}", PinFunction.UartTx, $"UART{n}"),
            new PinoutPad($"Rx{n}", PinFunction.UartRx, $"UART{n}"),
        })];

    private static PinoutPad[] SPads(int count) =>
        [.. Enumerable.Range(1, count).Select(n => new PinoutPad($"S{n}", PinFunction.Pwm))];

    private static TimerOutput[] SOutputs(int count) =>
        [.. Enumerable.Range(1, count).Select(n => new TimerOutput("TIM1", $"CH{n}", "TIM_USE_MC_MOTOR", $"S{n}"))];

    private static PinoutPad[] I2cPads(string group) =>
        [new("SDA", PinFunction.I2cSda, group), new("SCL", PinFunction.I2cScl, group)];

    private static PinoutPad[] ServoPads() =>
        [new("S1", PinFunction.Pwm, Note: "TIM8_CH4, motor 1"), new("S2", PinFunction.Pwm, Note: "TIM1_CH3N")];
}
