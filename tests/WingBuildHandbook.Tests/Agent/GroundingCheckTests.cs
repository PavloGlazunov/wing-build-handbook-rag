using FluentAssertions;
using WingBuildHandbook.Core.Agent;
using WingBuildHandbook.Core.Ingest;
using WingBuildHandbook.Core.VectorStore;

namespace WingBuildHandbook.Tests.Agent;

public class GroundingCheckTests
{
    private static DocChunk Chunk(string text, string source = "F405-WTE_Manual.pdf", int? page = 3) =>
        new(text, source, page, 0, DocType.Diagram, "matek-f405-wte");

    [Fact]
    public void Check_AnswerWithoutCitationsOrPadNames_IsClean()
    {
        // Arrange
        const string answer = "Так, сумісні: обидва підтримують CRSF.";
        DocChunk[] retrieved = [];

        // Act
        var report = GroundingCheck.Check(answer, retrieved);

        // Assert
        report.IsClean.Should().BeTrue();
    }

    [Fact]
    public void Check_CitationWithShortenedSourceName_Resolves()
    {
        // Arrange
        const string answer = "GPS на UART5 [F405 p.3].";
        DocChunk[] retrieved = [Chunk("GPS: TX5 RX5 (UART5)")];

        // Act
        var report = GroundingCheck.Check(answer, retrieved);

        // Assert
        report.UnresolvedCitations.Should().BeEmpty();
    }

    [Fact]
    public void Check_CitationWithFullFileName_Resolves()
    {
        // Arrange
        const string answer = "Див. [F405-WTE_Manual.pdf p.3].";
        DocChunk[] retrieved = [Chunk("anything")];

        // Act
        var report = GroundingCheck.Check(answer, retrieved);

        // Assert
        report.UnresolvedCitations.Should().BeEmpty();
    }

    [Fact]
    public void Check_CitationOfPageNotRetrieved_IsReportedAsUnresolved()
    {
        // Arrange
        const string answer = "5V tolerant [F405 p.5].";
        DocChunk[] retrieved = [Chunk("GPS: TX5 RX5", page: 3)];

        // Act
        var report = GroundingCheck.Check(answer, retrieved);

        // Assert
        report.UnresolvedCitations.Should().Equal("[F405 p.5]");
        report.IsClean.Should().BeFalse();
    }

    [Fact]
    public void Check_CitationOfSourceNotRetrieved_IsReportedAsUnresolved()
    {
        // Arrange
        const string answer = "Див. [Pixhawk p.3].";
        DocChunk[] retrieved = [Chunk("text", page: 3)];

        // Act
        var report = GroundingCheck.Check(answer, retrieved);

        // Assert
        report.UnresolvedCitations.Should().Equal("[Pixhawk p.3]");
    }

    [Fact]
    public void Check_PadNamesWithDifferentCase_MatchRetrievedText()
    {
        // Arrange
        const string answer = "Паяй на Tx5, Rx5 і 4V5.";
        DocChunk[] retrieved = [Chunk("GPS pads: TX5, RX5, 4v5, G")];

        // Act
        var report = GroundingCheck.Check(answer, retrieved);

        // Assert
        report.UnsupportedTokens.Should().BeEmpty();
    }

    [Fact]
    public void Check_PadNameAbsentFromRetrievedText_IsReportedOnce()
    {
        // Arrange
        const string answer = "Паяй на TX9. Ще раз: TX9 і RX5.";
        DocChunk[] retrieved = [Chunk("GPS pads: TX5, RX5")];

        // Act
        var report = GroundingCheck.Check(answer, retrieved);

        // Assert
        report.UnsupportedTokens.Should().Equal("TX9");
    }

    [Fact]
    public void Check_UartNumberWithTxOrRxPad_IsSupported()
    {
        // Arrange
        const string answer = "GPS іде на UART5.";
        DocChunk[] retrieved = [Chunk("GPS pads: TX5, RX5")];

        // Act
        var report = GroundingCheck.Check(answer, retrieved);

        // Assert
        report.UnsupportedTokens.Should().BeEmpty();
    }

    [Fact]
    public void Check_UartNumberWithNoMatchingPad_IsReported()
    {
        // Arrange
        const string answer = "GPS іде на UART7.";
        DocChunk[] retrieved = [Chunk("GPS pads: TX5, RX5")];

        // Act
        var report = GroundingCheck.Check(answer, retrieved);

        // Assert
        report.UnsupportedTokens.Should().Equal("UART7");
    }

    [Fact]
    public void Check_PadNamesInToolText_AreSupported()
    {
        // Arrange
        const string answer = "GPS TX goes to Rx5 on UART5.";
        DocChunk[] retrieved = [];
        string[] otherSources = ["| GPS | TX | Rx5 | UART5 data |"];

        // Act
        var report = GroundingCheck.Check(answer, retrieved, otherSources: otherSources);

        // Assert
        report.UnsupportedTokens.Should().BeEmpty();
    }

    [Fact]
    public void Check_CitationLookalikeInToolText_DoesNotResolveCitation()
    {
        // Arrange
        const string answer = "See [F405 p.3].";
        DocChunk[] retrieved = [];
        string[] otherSources = ["F405 page 3 TX5"];

        // Act
        var report = GroundingCheck.Check(answer, retrieved, otherSources: otherSources);

        // Assert
        report.UnresolvedCitations.Should().Equal("[F405 p.3]");
    }

    private static GroundingReport Stated(string answer, params string[] texts) =>
        GroundingCheck.Check(answer, [Chunk("GPS pads: TX5 RX5 4V5")], stated: texts);

    [Fact]
    public void Check_VoltageOrCurrentNoTextStates_IsFlagged()
    {
        // Arrange
        const string answer = "GPS живиться від 5 V, регулятор витримує 60 A.";
        const string toolResult = """{"inputVoltageMaxV":5.5,"maxCurrentA":35}""";

        // Act
        var report = Stated(answer, toolResult);

        // Assert
        report.UnsupportedTokens.Should().Equal("5 V", "60 A");
    }

    [Fact]
    public void Check_NumberInToolResultChunksOrQuestion_IsAccepted()
    {
        // Arrange
        var chunk = Chunk("VBAT 7-27V, 4,5 A max");
        const string answer = "Вхід 7-27 V, до 4.5 A, а ти писав про 12 V.";
        string[] stated = ["Мій BEC дає 12 V"];

        // Act
        var report = GroundingCheck.Check(answer, [chunk], stated: stated);

        // Assert
        report.IsClean.Should().BeTrue();
    }

    [Fact]
    public void Check_CyrillicUnitsAndPadName_FlagsOnlyUnstatedVoltage()
    {
        // Arrange
        const string answer = "Живлення 9 В, струм 3 А, пад 4V5.";
        const string toolResult = "5V and 3A only";

        // Act
        var report = Stated(answer, toolResult);

        // Assert
        report.UnsupportedTokens.Should().Equal("9 В");
    }

    [Theory]
    [InlineData("Батарея 6S, це 25.2 V повністю заряджена.")]
    [InlineData("Три банки: 11.1 V номінально.")]
    public void Check_PackVoltageWorkedOutFromCellCount_IsNotFlagged(string answer)
    {
        // Arrange
        const string toolResult = "6S and 3S";

        // Act
        var report = Stated(answer, toolResult);

        // Assert
        report.UnsupportedTokens.Should().BeEmpty();
    }

    [Fact]
    public void Check_ComponentIdNoToolOrDocumentMentions_IsFlagged()
    {
        // Arrange
        const string answer = "Бери `matek-h743-slim` або `matek-f405-wte`.";
        const string toolResult = """{"results":[{"id":"matek-f405-wte"}]}""";

        // Act
        var report = Stated(answer, toolResult);

        // Assert
        report.UnsupportedTokens.Should().Equal("matek-h743-slim");
    }

    [Fact]
    public void Check_CitationLabelAndHyphenatedWord_AreNotTakenForComponentIds()
    {
        // Arrange
        const string answer = "Це plug-and-play, див. [matek-f405-wte-manual p.3] і 4-in-1.";
        const string toolResult = "x";

        // Act
        var report = Stated(answer, toolResult);

        // Assert
        report.UnresolvedCitations.Should().Equal("[matek-f405-wte-manual p.3]");
        report.UnsupportedTokens.Should().BeEmpty();
    }

    [Fact]
    public void Check_WithoutStatedTexts_SkipsNumberAndIdChecks()
    {
        // Arrange
        const string answer = "Живлення 99 V, плата matek-h743-slim.";
        DocChunk[] retrieved = [];

        // Act
        var report = GroundingCheck.Check(answer, retrieved);

        // Assert
        report.IsClean.Should().BeTrue();
    }
}
