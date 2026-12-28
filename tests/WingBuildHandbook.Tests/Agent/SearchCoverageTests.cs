using FluentAssertions;
using WingBuildHandbook.Core.Agent;
using WingBuildHandbook.Core.Catalog;
using WingBuildHandbook.Core.Ingest;
using WingBuildHandbook.Core.VectorStore;
using WingBuildHandbook.Tests.Catalog;

namespace WingBuildHandbook.Tests.Agent;

public class SearchCoverageTests
{
    private static readonly ComponentRouter Router = new(CatalogStore.Load(CatalogStoreTests.TestCatalogDir).All);

    private static SearchHit Hit(string text, string? componentId, DocType type = DocType.Datasheet) =>
        new(new DocChunk(text, "doc.pdf", 1, 0, type, componentId), 0.5f);

    private static readonly SearchHit F405Page = Hit("UART2 pads TX2/RX2 for GPS", "matek-f405-wte");
    private static readonly SearchHit GuidePage = Hit("ELRS 900 MHz for long range", null, DocType.Guide);

    [Fact]
    public void Assess_QuestionNamesTwoPartsAndOnlyOneHasResults_ReportsTheOtherOne()
    {
        // Arrange
        const string query = "GPS M10Q-5883 on the F405-WTE";

        // Act
        var report = SearchCoverage.Assess(query, query, null, null, [F405Page, GuidePage], Router);

        // Assert
        report.Should().NotBeNull();
        report!.Complete.Should().BeFalse();
        report.MissingComponentIds.Should().Equal("matek-m10q-5883");
        report.MissingTerms.Should().BeEmpty();
        report.Hint.Should().Contain("matek-m10q-5883").And.Contain("componentId");
    }

    [Fact]
    public void Assess_EveryNamedPartHasAResult_ReturnsNull()
    {
        // Arrange
        const string query = "GPS M10Q-5883 on the F405-WTE";
        SearchHit[] hits = [F405Page, Hit("M10Q-5883 TX RX pads", "matek-m10q-5883")];

        // Act
        var report = SearchCoverage.Assess(query, query, null, null, hits, Router);

        // Assert
        report.Should().BeNull();
    }

    [Fact]
    public void Assess_NamedPartInTheUsersWordsOnly_IsStillChecked()
    {
        // Arrange: the model's English rewrite dropped the board, the question named it.
        var report = SearchCoverage.Assess("куди паяти GPS на F405-WTE", "GPS UART pads", null, null, [GuidePage], Router);

        // Assert
        report!.MissingComponentIds.Should().Equal("matek-f405-wte");
    }

    [Fact]
    public void Assess_ExplicitComponentId_SkipsTheNamedPartCheck()
    {
        // Arrange: the model already chose the documents; a second part in the wording is not a gap of this search.
        const string query = "GPS M10Q-5883 on the F405-WTE";

        // Act
        var report = SearchCoverage.Assess(query, query, "matek-f405-wte", null, [F405Page], Router);

        // Assert
        report.Should().BeNull();
    }

    [Fact]
    public void Assess_GuideSearch_SkipsTheNamedPartCheck()
    {
        // Arrange
        const string query = "iNav GPS setup for the F405-WTE";

        // Act
        var report = SearchCoverage.Assess(query, query, null, DocType.Guide, [GuidePage], Router);

        // Assert
        report.Should().BeNull();
    }

    [Fact]
    public void Assess_IdentifierInNoResult_ReportsTheTerm()
    {
        // Arrange
        const string searched = "ME6206 regulator dropout";

        // Act
        var report = SearchCoverage.Assess(searched, searched, null, null, [F405Page, GuidePage], Router);

        // Assert
        report!.MissingTerms.Should().Equal("ME6206");
        report.MissingComponentIds.Should().BeEmpty();
        report.Hint.Should().Contain("ME6206").And.Contain("englishQuery");
    }

    [Fact]
    public void Assess_IdentifierWrittenWithOtherSeparators_CountsAsPresent()
    {
        // Arrange
        const string searched = "ICM42688-P gyro range";
        SearchHit[] hits = [Hit("The icm 42688 p gyro reads up to 2000 dps", null)];

        // Act
        var report = SearchCoverage.Assess(searched, searched, null, null, hits, Router);

        // Assert
        report.Should().BeNull();
    }

    [Fact]
    public void Assess_CatalogNameLookingLikeAPartNumber_IsNotATerm()
    {
        // Arrange: "M10Q-5883" is a catalog name, so it is a named part, not an identifier to find word for word.
        const string searched = "M10Q-5883 pinout";
        SearchHit[] hits = [Hit("TX RX pads of the module", "matek-m10q-5883")];

        // Act
        var report = SearchCoverage.Assess(searched, searched, null, null, hits, Router);

        // Assert
        report.Should().BeNull();
    }

    [Fact]
    public void Assess_NoHits_ReturnsNullBecauseTheEmptyResultHasItsOwnHint() =>
        SearchCoverage.Assess("ME6206 on the F405-WTE", "ME6206 on the F405-WTE", null, null, [], Router).Should().BeNull();

    [Fact]
    public void Assess_PartAndTermBothMissing_ReportsBothInOneHint()
    {
        // Arrange
        const string searched = "ME6206 next to the M10Q-5883";

        // Act
        var report = SearchCoverage.Assess(searched, searched, null, null, [F405Page], Router);

        // Assert
        report!.MissingComponentIds.Should().Equal("matek-m10q-5883");
        report.MissingTerms.Should().Equal("ME6206");
        report.Hint.Should().Contain("matek-m10q-5883").And.Contain("ME6206");
    }
}
