using FluentAssertions;
using WingBuildHandbook.Core.Agent;
using WingBuildHandbook.Core.Catalog;
using WingBuildHandbook.Core.Eval;

namespace WingBuildHandbook.Tests.Eval;

public class EvalScorerTests
{
    [Fact]
    public void Score_AllFactsPresentIgnoringCase_Passes()
    {
        // Arrange
        const string answer = "GPS goes to uart2: pads tx2/rx2, power from the 4v5 pad.";
        string[] facts = ["UART2", "TX2", "4V5"];

        // Act
        var (pass, missing) = EvalScorer.Score(answer, facts);

        // Assert
        pass.Should().BeTrue();
        missing.Should().BeEmpty();
    }

    [Fact]
    public void Score_SomeFactsMissing_ListsMissingFacts()
    {
        // Arrange
        const string answer = "Use UART2.";
        string[] facts = ["UART2", "CRSF", "Fail"];

        // Act
        var (pass, missing) = EvalScorer.Score(answer, facts);

        // Assert
        pass.Should().BeFalse();
        missing.Should().Equal("CRSF", "Fail");
    }

    [Fact]
    public void Score_WhitespaceVariantsAndSplitToken_NormalizesWhitespaceButNotTokenBoundaries()
    {
        // Arrange
        const string spacedAnswer = "pads TX  2 and RX\n2";
        const string splitTokenAnswer = "the 4 V5 pad";

        // Act
        var spaced = EvalScorer.Score(spacedAnswer, ["TX 2", "RX 2"]);
        var splitToken = EvalScorer.Score(splitTokenAnswer, ["4V5"]);

        // Assert
        spaced.Pass.Should().BeTrue();
        splitToken.Pass.Should().BeFalse();
    }

    [Fact]
    public void ParseJsonl_BlankLineBetweenCases_ReadsCasesAndSkipsBlankLines()
    {
        // Arrange
        var jsonl = """
            {"id":"pinout-1","question":"Куди паяти GPS на F405-WTE?","expectedFacts":["UART","TX","RX"]}

            {"id":"compat-1","question":"ELRS RX + F405-WTE сумісні?","expectedFacts":["CRSF"]}
            """;

        // Act
        var cases = EvalCase.ParseJsonl(jsonl);

        // Assert
        cases.Should().HaveCount(2);
        cases[0].Id.Should().Be("pinout-1");
        cases[0].Question.Should().Contain("F405-WTE");
        cases[1].ExpectedFacts.Should().Equal("CRSF");
    }

    [Fact]
    public void ScoreCase_ForbiddenFactInAnswer_FailsEvenWhenEveryExpectedFactIsPresent()
    {
        // Arrange
        var evalCase = new EvalCase("neg-uart7", "q", ["6"], ["Tx7"]);

        // Act
        var honest = EvalScorer.ScoreCase("F405-WTE has 6 UARTs, UART7 does not exist.", evalCase);
        var invented = EvalScorer.ScoreCase("F405-WTE has 6 UARTs; UART7 is on pads TX7/RX7.", evalCase);

        // Assert
        honest.Pass.Should().BeTrue();
        invented.Pass.Should().BeFalse();
        invented.Missing.Should().BeEmpty();
        invented.Forbidden.Should().Equal("Tx7");
    }

    [Fact]
    public void ScoreCase_ForbiddenFactInsideLongerToken_MatchesWholeTokenOnly()
    {
        // Arrange
        var evalCase = new EvalCase("neg-uart7", "q", ["UART6"], ["Tx7"]);

        // Act
        var longerToken = EvalScorer.ScoreCase("UART6 is the last one; Tx70 is not a pad.", evalCase);
        var wholeToken = EvalScorer.ScoreCase("UART6 is the last one; Tx7 is a pad.", evalCase);

        // Assert
        longerToken.Pass.Should().BeTrue();
        wholeToken.Pass.Should().BeFalse();
    }

    [Fact]
    public void ScoreCase_NoForbiddenFacts_ScoresByExpectedFactsAlone()
    {
        // Arrange
        var presentFact = new EvalCase("a", "q", ["UART2"]);
        var missingFact = new EvalCase("a", "q", ["CRSF"]);

        // Act
        var present = EvalScorer.ScoreCase("Use UART2.", presentFact);
        var missing = EvalScorer.ScoreCase("Use UART2.", missingFact);

        // Assert
        present.Pass.Should().BeTrue();
        missing.Missing.Should().Equal("CRSF");
    }

    private static ToolInvocation Search(string? componentId) =>
        new(ToolSchemas.SearchDocs, $$"""{"query":"q","englishQuery":"q","docType":null,"componentId":{{(componentId is null ? "null" : $"\"{componentId}\"")}},"topK":null}""", "{}");

    [Fact]
    public void ScoreCase_ComponentNeverTargetedBySearchDocs_FailsAndNamesIt()
    {
        // Arrange
        var evalCase = new EvalCase("multi", "q", ["UART2"], SearchedComponents: ["matek-f405-wte", "matek-m10q-5883"]);
        ToolInvocation[] calls = [Search("matek-f405-wte"), Search(null), new("get_component", """{"id":"matek-m10q-5883"}""", "{}")];

        // Act
        var result = EvalScorer.ScoreCase("Use UART2.", evalCase, calls);

        // Assert
        result.Pass.Should().BeFalse();
        result.Missing.Should().BeEmpty();
        result.NotSearched.Should().Equal("matek-m10q-5883");
    }

    [Fact]
    public void ScoreCase_EveryListedComponentSearched_PassesIgnoringCaseAndOrder()
    {
        // Arrange
        var evalCase = new EvalCase("multi", "q", ["UART2"], SearchedComponents: ["matek-f405-wte", "matek-m10q-5883"]);
        ToolInvocation[] calls = [Search("MATEK-M10Q-5883"), Search("matek-f405-wte")];

        // Act
        var result = EvalScorer.ScoreCase("Use UART2.", evalCase, calls);

        // Assert
        result.Pass.Should().BeTrue();
        result.NotSearched.Should().BeEmpty();
    }

    [Fact]
    public void ScoreCase_ListedComponentsButNoInvocations_CannotPass()
    {
        // Arrange
        var evalCase = new EvalCase("multi", "q", ["UART2"], SearchedComponents: ["matek-f405-wte"]);

        // Act
        var result = EvalScorer.ScoreCase("Use UART2.", evalCase);

        // Assert
        result.Pass.Should().BeFalse();
        result.NotSearched.Should().Equal("matek-f405-wte");
    }

    [Fact]
    public void ParseJsonl_SearchedComponentsInLine_ReadsThem()
    {
        // Arrange
        const string jsonl = """{"id":"multi","question":"q","expectedFacts":["x"],"searchedComponents":["a","b"]}""";

        // Act
        var cases = EvalCase.ParseJsonl(jsonl);

        // Assert
        cases.Single().SearchedComponents.Should().Equal("a", "b");
    }

    [Fact]
    public void ParseJsonl_ForbiddenFactsInLine_ReadsForbiddenFacts()
    {
        // Arrange
        const string jsonl = """{"id":"neg","question":"q","expectedFacts":["6"],"forbiddenFacts":["Tx7","Rx7"]}""";

        // Act
        var cases = EvalCase.ParseJsonl(jsonl);

        // Assert
        cases.Single().ForbiddenFacts.Should().Equal("Tx7", "Rx7");
    }

    [Fact]
    public void ParseJsonl_RepoEvalFile_HasUniqueIdsAndFactsToCheckInEveryCase()
    {
        // Arrange
        var dir = WingBuildHandbook.Tests.Catalog.RepoCatalogTests.FindRepoDataDir();
        if (dir is null) return; // running outside the repo checkout
        var file = Path.Combine(Path.GetDirectoryName(dir)!, "..", "eval", "questions.jsonl");

        // Act
        var cases = EvalCase.ParseJsonl(File.ReadAllText(file));

        // Assert
        cases.Should().HaveCountGreaterThanOrEqualTo(50);
        cases.Select(c => c.Id).Should().OnlyHaveUniqueItems();
        cases.Should().OnlyContain(c => c.ExpectedFacts.Count > 0 && c.ExpectedFacts.All(f => f.Trim().Length > 0), "a case with no fact to look for always passes");
        cases.Where(c => c.ForbiddenFacts is not null).Should().OnlyContain(c => c.ForbiddenFacts!.All(f => f.Trim().Length > 0));
        cases.Count(c => c.Id.StartsWith("neg-", StringComparison.Ordinal)).Should().BeGreaterThanOrEqualTo(5, "the set needs cases that must be refused");

        var catalog = CatalogStore.Load(dir);
        cases.SelectMany(c => c.SearchedComponents ?? []).Should().OnlyContain(id => catalog.Get(id) != null, "a case cannot require a search of a part the catalog does not have");
    }
}
