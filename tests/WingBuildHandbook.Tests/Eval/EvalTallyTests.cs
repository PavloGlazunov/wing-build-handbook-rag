using FluentAssertions;
using WingBuildHandbook.Core.Eval;

namespace WingBuildHandbook.Tests.Eval;

public class EvalTallyTests
{
    [Fact]
    public void A_case_that_threw_counts_as_attempted_and_not_passed()
    {
        var tally = new EvalTally();
        for (var i = 0; i < 7; i++) tally.Scored(true);
        for (var i = 0; i < 3; i++) tally.Error();

        tally.Attempted.Should().Be(10);
        tally.Percent.Should().Be(70);
        tally.Summary().Should().StartWith("7/10 passed (70 %)").And.Contain("3 error(s)");
        tally.ExitCode.Should().Be(1);
    }

    [Fact]
    public void A_skipped_case_is_not_attempted_and_does_not_change_the_exit_code()
    {
        var tally = new EvalTally();
        tally.Scored(true);
        tally.Scored(false);
        tally.Skip();

        tally.Attempted.Should().Be(2);
        tally.Percent.Should().Be(50);
        tally.Summary().Should().Contain("1 skipped");
        tally.ExitCode.Should().Be(0, "a wrong answer is a result, not a failed run");
    }

    [Fact]
    public void An_empty_run_is_zero_percent_and_does_not_divide_by_zero()
    {
        var tally = new EvalTally();

        tally.Percent.Should().Be(0);
        tally.Summary().Should().Be("0/0 passed (0 %)");
    }
}
