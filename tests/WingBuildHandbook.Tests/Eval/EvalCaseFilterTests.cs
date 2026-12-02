using FluentAssertions;
using WingBuildHandbook.Core.Eval;

namespace WingBuildHandbook.Tests.Eval;

public class EvalCaseFilterTests
{
    private static readonly IReadOnlyList<EvalCase> Cases =
    [
        new("pinout-gps", "q1", ["TX5"]),
        new("compat-rx", "q2", ["CRSF"]),
        new("wiring-full", "q3", ["Rx5"]),
    ];

    [Fact]
    public void Only_the_named_cases_are_kept_in_file_order()
    {
        EvalCase.Filter(Cases, ["wiring-full", "pinout-gps"]).Select(c => c.Id).Should().Equal("pinout-gps", "wiring-full");
    }

    [Fact]
    public void Ids_match_ignoring_case()
    {
        EvalCase.Filter(Cases, ["COMPAT-RX"]).Should().ContainSingle().Which.Id.Should().Be("compat-rx");
    }

    [Fact]
    public void No_ids_means_every_case()
    {
        EvalCase.Filter(Cases, []).Should().HaveCount(3);
    }

    [Fact]
    public void An_unknown_id_is_an_error_that_lists_the_valid_ones()
    {
        var act = () => EvalCase.Filter(Cases, ["nope"]);

        act.Should().Throw<ArgumentException>().WithMessage("*nope*").WithMessage("*pinout-gps*");
    }
}
