using FluentAssertions;
using WingBuildHandbook.Core.Eval;

namespace WingBuildHandbook.Tests.Eval;

public class EvalTallyTests
{
    [Fact]
    public void Error_ThrownCases_CountAsAttemptedAndNotPassed()
    {
        // Arrange
        var tally = new EvalTally();
        for (var i = 0; i < 7; i++) tally.Scored(true);
        for (var i = 0; i < 3; i++) tally.Error();

        // Act
        var summary = tally.Summary();

        // Assert
        tally.Attempted.Should().Be(10);
        tally.Percent.Should().Be(70);
        summary.Should().StartWith("7/10 passed (70 %)").And.Contain("3 error(s)");
        tally.ExitCode.Should().Be(1);
    }

    [Fact]
    public void Skip_SkippedCase_IsNotAttemptedAndKeepsExitCodeZero()
    {
        // Arrange
        var tally = new EvalTally();
        tally.Scored(true);
        tally.Scored(false);

        // Act
        tally.Skip();

        // Assert
        tally.Attempted.Should().Be(2);
        tally.Percent.Should().Be(50);
        tally.Summary().Should().Contain("1 skipped");
        tally.ExitCode.Should().Be(0, "a wrong answer is a result, not a failed run");
    }

    [Fact]
    public void Summary_EmptyRun_IsZeroPercentWithoutDividingByZero()
    {
        // Arrange
        var tally = new EvalTally();

        // Act
        var summary = tally.Summary();

        // Assert
        tally.Percent.Should().Be(0);
        summary.Should().Be("0/0 passed (0 %)");
    }
}
