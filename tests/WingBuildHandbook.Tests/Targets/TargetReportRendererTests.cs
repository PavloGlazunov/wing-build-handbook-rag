using FluentAssertions;
using WingBuildHandbook.Domain.Catalog;
using WingBuildHandbook.Domain.Compatibility;
using WingBuildHandbook.Domain.Targets;

namespace WingBuildHandbook.Tests.Targets;

public class TargetReportRendererTests
{
    [Fact]
    public void Render_FindingsAndConditionals_ContainsTableRowsAndConditionalNote()
    {
        // Arrange
        var component = TargetCrossCheckTests.Board(uartCount: null, servoOutputs: 12, pinout: null);
        var target = TargetCrossCheckTests.Target(uarts: [1], i2c: [], timers: [], maxPwm: 11, conditionals: true);
        List<TargetFinding> findings =
        [
            new("uart.count", TargetVerdict.Unknown, "Catalog has no UART count.", [new MissingField("test-fc", "uartCount")]),
            new("pwm.count", TargetVerdict.Mismatch, "Catalog lists 12 servo outputs, target drives 11."),
        ];

        // Act
        var markdown = TargetReportRenderer.Render(component, "8.0.1", target, findings);

        // Assert
        markdown.Should().Contain("test-fc").And.Contain("Test FC").And.Contain("TESTTARGET").And.Contain("8.0.1");
        markdown.Should().Contain("#if");
        markdown.Should().Contain("| Check | Verdict | Detail |");
        markdown.Should().Contain("| pwm.count | Mismatch |");
        markdown.Should().Contain("| uart.count | Unknown |").And.Contain("test-fc.uartCount");
    }

    [Fact]
    public void Render_NoConditionals_OmitsNote()
    {
        // Arrange
        var component = TargetCrossCheckTests.Board(uartCount: 1, servoOutputs: null, pinout: null);
        var target = TargetCrossCheckTests.Target(uarts: [1], i2c: [], timers: [], maxPwm: null);

        // Act
        var markdown = TargetReportRenderer.Render(component, "8.0.1", target, TargetCrossCheck.Run(component, target));

        // Assert
        markdown.Should().NotContain("#if");
    }
}
