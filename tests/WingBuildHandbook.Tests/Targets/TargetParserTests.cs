using FluentAssertions;
using WingBuildHandbook.Domain.Targets;

namespace WingBuildHandbook.Tests.Targets;

public class TargetParserTests
{
    [Fact]
    public void Parse_UseUartAndI2cDefines_CollectsNumbers()
    {
        // Arrange
        const string header = """
            #define USE_UART1
            #define USE_UART3
            #define USE_UART6
            #define USE_I2C_DEVICE_1
            #define USE_I2C
            #define USE_SOFTSERIAL1
            """;

        // Act
        var target = TargetParser.Parse("TEST", header, "");

        // Assert
        target.Uarts.Should().BeEquivalentTo([1, 3, 6]);
        target.I2cBuses.Should().BeEquivalentTo([1]);
    }

    [Fact]
    public void Parse_MaxPwmOutputPorts_ReadsNumber()
    {
        // Arrange
        const string with = "#define MAX_PWM_OUTPUT_PORTS    11";
        const string without = "#define USE_UART1";

        // Act
        var present = TargetParser.Parse("TEST", with, "");
        var absent = TargetParser.Parse("TEST", without, "");

        // Assert
        present.MaxPwmOutputPorts.Should().Be(11);
        absent.MaxPwmOutputPorts.Should().BeNull();
    }

    [Fact]
    public void Parse_DefTimLines_ReadsTimerChannelUseAndLabel()
    {
        // Arrange
        const string source = """
            timerHardware_t timerHardware[] = {
                DEF_TIM(TIM1,  CH3N, PB15, TIM_USE_OUTPUT_AUTO,   0, 0), // S3 D(2,6,0) UP256
                DEF_TIM(TIM3, CH4, PB1, TIM_USE_LED, 0, 0), // 2812LED
            };
            """;

        // Act
        var target = TargetParser.Parse("TEST", "", source);

        // Assert
        target.Timers.Should().Equal(
            new TimerOutput("TIM1", "CH3N", "TIM_USE_OUTPUT_AUTO", "S3"),
            new TimerOutput("TIM3", "CH4", "TIM_USE_LED", null));
    }

    [Fact]
    public void Parse_CommentedOutDefTim_IsIgnored()
    {
        // Arrange
        const string source = """
            // DEF_TIM(TIM9, CH2, PA3, TIM_USE_PPM, 0, 0), //RX2
                DEF_TIM(TIM4, CH1, PB6, TIM_USE_OUTPUT_AUTO, 0, 0), // S1
            """;

        // Act
        var target = TargetParser.Parse("TEST", "", source);

        // Assert
        target.Timers.Should().ContainSingle().Which.Timer.Should().Be("TIM4");
    }

    [Fact]
    public void Parse_PreprocessorConditionals_TakesUnionAndFlags()
    {
        // Arrange
        const string conditional = """
            #if defined(X_SD)
            #define USE_UART4
            #else
            #define USE_UART5
            #endif
            """;
        const string plain = "#define USE_UART4";

        // Act
        var withIf = TargetParser.Parse("TEST", conditional, "");
        var withoutIf = TargetParser.Parse("TEST", plain, "");

        // Assert
        withIf.Uarts.Should().BeEquivalentTo([4, 5]);
        withIf.HasConditionals.Should().BeTrue();
        withoutIf.HasConditionals.Should().BeFalse();
    }

    [Fact]
    public void Parse_ConditionalAroundDefTim_FlagsConditionalsAndKeepsTimer()
    {
        // Arrange
        const string source = """
            #ifdef X_SD
                DEF_TIM(TIM4, CH1, PB6, TIM_USE_OUTPUT_AUTO, 0, 0), // S1
            #endif
            """;

        // Act
        var target = TargetParser.Parse("TEST", "#define USE_UART1", source);

        // Assert
        target.HasConditionals.Should().BeTrue();
        target.Timers.Should().ContainSingle().Which.Label.Should().Be("S1");
    }
}
