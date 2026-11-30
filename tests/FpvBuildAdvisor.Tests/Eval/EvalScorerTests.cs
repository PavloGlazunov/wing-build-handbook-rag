using FluentAssertions;
using FpvBuildAdvisor.Core.Eval;

namespace FpvBuildAdvisor.Tests.Eval;

public class EvalScorerTests
{
    [Fact]
    public void Score_passes_when_all_facts_present_case_insensitively()
    {
        var (pass, missing) = EvalScorer.Score("GPS goes to uart2: pads tx2/rx2, power from the 4v5 pad.", ["UART2", "TX2", "4V5"]);

        pass.Should().BeTrue();
        missing.Should().BeEmpty();
    }

    [Fact]
    public void Score_lists_missing_facts()
    {
        var (pass, missing) = EvalScorer.Score("Use UART2.", ["UART2", "CRSF", "Fail"]);

        pass.Should().BeFalse();
        missing.Should().Equal("CRSF", "Fail");
    }

    [Fact]
    public void Score_normalizes_whitespace_but_not_token_boundaries()
    {
        EvalScorer.Score("pads TX  2 and RX\n2", ["TX 2", "RX 2"]).Pass.Should().BeTrue();
        EvalScorer.Score("the 4 V5 pad", ["4V5"]).Pass.Should().BeFalse();
    }

    [Fact]
    public void Parse_jsonl_reads_cases_and_skips_blank_lines()
    {
        var jsonl = """
            {"id":"pinout-1","question":"Куди паяти GPS на F405-WTE?","expectedFacts":["UART","TX","RX"]}

            {"id":"compat-1","question":"ELRS RX + F405-WTE сумісні?","expectedFacts":["CRSF"]}
            """;

        var cases = EvalCase.ParseJsonl(jsonl);

        cases.Should().HaveCount(2);
        cases[0].Id.Should().Be("pinout-1");
        cases[0].Question.Should().Contain("F405-WTE");
        cases[1].ExpectedFacts.Should().Equal("CRSF");
    }
}
