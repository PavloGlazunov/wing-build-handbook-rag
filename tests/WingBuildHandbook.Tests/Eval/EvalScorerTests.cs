using FluentAssertions;
using WingBuildHandbook.Core.Eval;

namespace WingBuildHandbook.Tests.Eval;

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

    [Fact]
    public void A_forbidden_fact_in_the_answer_fails_the_case_even_when_every_expected_fact_is_there()
    {
        var evalCase = new EvalCase("neg-uart7", "q", ["6"], ["Tx7"]);

        var honest = EvalScorer.ScoreCase("F405-WTE has 6 UARTs, UART7 does not exist.", evalCase);
        var invented = EvalScorer.ScoreCase("F405-WTE has 6 UARTs; UART7 is on pads TX7/RX7.", evalCase);

        honest.Pass.Should().BeTrue();
        invented.Pass.Should().BeFalse();
        invented.Missing.Should().BeEmpty();
        invented.Forbidden.Should().Equal("Tx7");
    }

    [Fact]
    public void A_forbidden_fact_is_matched_as_a_whole_token()
    {
        var evalCase = new EvalCase("neg-uart7", "q", ["UART6"], ["Tx7"]);

        EvalScorer.ScoreCase("UART6 is the last one; Tx70 is not a pad.", evalCase).Pass.Should().BeTrue();
        EvalScorer.ScoreCase("UART6 is the last one; Tx7 is a pad.", evalCase).Pass.Should().BeFalse();
    }

    [Fact]
    public void A_case_without_forbidden_facts_is_scored_by_the_expected_facts_alone()
    {
        EvalScorer.ScoreCase("Use UART2.", new EvalCase("a", "q", ["UART2"])).Pass.Should().BeTrue();
        EvalScorer.ScoreCase("Use UART2.", new EvalCase("a", "q", ["CRSF"])).Missing.Should().Equal("CRSF");
    }

    [Fact]
    public void Forbidden_facts_are_read_from_the_jsonl_line()
    {
        var cases = EvalCase.ParseJsonl("""{"id":"neg","question":"q","expectedFacts":["6"],"forbiddenFacts":["Tx7","Rx7"]}""");

        cases.Single().ForbiddenFacts.Should().Equal("Tx7", "Rx7");
    }

    [Fact]
    public void The_eval_file_has_unique_ids_and_facts_to_check_in_every_case()
    {
        var dir = WingBuildHandbook.Tests.Catalog.RepoCatalogTests.FindRepoDataDir();
        if (dir is null) return; // running outside the repo checkout
        var file = Path.Combine(Path.GetDirectoryName(dir)!, "..", "eval", "questions.jsonl");

        var cases = EvalCase.ParseJsonl(File.ReadAllText(file));

        cases.Should().HaveCountGreaterThanOrEqualTo(50);
        cases.Select(c => c.Id).Should().OnlyHaveUniqueItems();
        cases.Should().OnlyContain(c => c.ExpectedFacts.Count > 0 && c.ExpectedFacts.All(f => f.Trim().Length > 0), "a case with no fact to look for always passes");
        cases.Where(c => c.ForbiddenFacts is not null).Should().OnlyContain(c => c.ForbiddenFacts!.All(f => f.Trim().Length > 0));
        cases.Count(c => c.Id.StartsWith("neg-", StringComparison.Ordinal)).Should().BeGreaterThanOrEqualTo(5, "the set needs cases that must be refused");
    }
}
