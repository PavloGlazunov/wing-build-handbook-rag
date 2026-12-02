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
    public void Answer_without_citations_or_pad_names_is_clean()
    {
        var report = GroundingCheck.Check("Так, сумісні: обидва підтримують CRSF.", []);

        report.IsClean.Should().BeTrue();
    }

    [Fact]
    public void Citation_with_a_shortened_source_name_resolves()
    {
        var report = GroundingCheck.Check("GPS на UART5 [F405 p.3].", [Chunk("GPS: TX5 RX5 (UART5)")]);

        report.UnresolvedCitations.Should().BeEmpty();
    }

    [Fact]
    public void Citation_with_the_full_file_name_resolves()
    {
        var report = GroundingCheck.Check("Див. [F405-WTE_Manual.pdf p.3].", [Chunk("anything")]);

        report.UnresolvedCitations.Should().BeEmpty();
    }

    [Fact]
    public void Citation_of_a_page_that_was_not_retrieved_is_reported()
    {
        var report = GroundingCheck.Check("5V tolerant [F405 p.5].", [Chunk("GPS: TX5 RX5", page: 3)]);

        report.UnresolvedCitations.Should().Equal("[F405 p.5]");
        report.IsClean.Should().BeFalse();
    }

    [Fact]
    public void Citation_of_a_source_that_was_not_retrieved_is_reported()
    {
        var report = GroundingCheck.Check("Див. [Pixhawk p.3].", [Chunk("text", page: 3)]);

        report.UnresolvedCitations.Should().Equal("[Pixhawk p.3]");
    }

    [Fact]
    public void Pad_names_match_retrieved_text_ignoring_case()
    {
        var report = GroundingCheck.Check("Паяй на Tx5, Rx5 і 4V5.", [Chunk("GPS pads: TX5, RX5, 4v5, G")]);

        report.UnsupportedTokens.Should().BeEmpty();
    }

    [Fact]
    public void Pad_name_absent_from_retrieved_text_is_reported_once()
    {
        var report = GroundingCheck.Check("Паяй на TX9. Ще раз: TX9 і RX5.", [Chunk("GPS pads: TX5, RX5")]);

        report.UnsupportedTokens.Should().Equal("TX9");
    }

    [Fact]
    public void Uart_number_is_supported_by_its_tx_or_rx_pad()
    {
        var report = GroundingCheck.Check("GPS іде на UART5.", [Chunk("GPS pads: TX5, RX5")]);

        report.UnsupportedTokens.Should().BeEmpty();
    }

    [Fact]
    public void Uart_number_with_no_matching_pad_is_reported()
    {
        var report = GroundingCheck.Check("GPS іде на UART7.", [Chunk("GPS pads: TX5, RX5")]);

        report.UnsupportedTokens.Should().Equal("UART7");
    }

    [Fact]
    public void Pad_names_are_also_supported_by_text_a_tool_returned()
    {
        var report = GroundingCheck.Check("GPS TX goes to Rx5 on UART5.", [], otherSources: ["| GPS | TX | Rx5 | UART5 data |"]);

        report.UnsupportedTokens.Should().BeEmpty();
    }

    [Fact]
    public void Tool_text_does_not_make_a_citation_resolve()
    {
        var report = GroundingCheck.Check("See [F405 p.3].", [], otherSources: ["F405 page 3 TX5"]);

        report.UnresolvedCitations.Should().Equal("[F405 p.3]");
    }
}
