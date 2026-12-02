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

    private static GroundingReport Stated(string answer, params string[] texts) =>
        GroundingCheck.Check(answer, [Chunk("GPS pads: TX5 RX5 4V5")], stated: texts);

    [Fact]
    public void A_voltage_or_current_that_no_text_states_is_flagged()
    {
        var report = Stated("GPS живиться від 5 V, регулятор витримує 60 A.", """{"inputVoltageMaxV":5.5,"maxCurrentA":35}""");

        report.UnsupportedTokens.Should().Equal("5 V", "60 A");
    }

    [Fact]
    public void A_number_found_in_a_tool_result_the_chunks_or_the_question_is_accepted()
    {
        var chunk = Chunk("VBAT 7-27V, 4,5 A max");
        var report = GroundingCheck.Check("Вхід 7-27 V, до 4.5 A, а ти писав про 12 V.", [chunk], stated: ["Мій BEC дає 12 V"]);

        report.IsClean.Should().BeTrue();
    }

    [Fact]
    public void Cyrillic_units_are_read_too_and_a_pad_name_is_not_a_voltage()
    {
        var report = Stated("Живлення 9 В, струм 3 А, пад 4V5.", "5V and 3A only");

        report.UnsupportedTokens.Should().Equal("9 В");
    }

    [Theory]
    [InlineData("Батарея 6S, це 25.2 V повністю заряджена.")]
    [InlineData("Три банки: 11.1 V номінально.")]
    public void A_pack_voltage_worked_out_from_the_cell_count_is_not_flagged(string answer)
    {
        Stated(answer, "6S and 3S").UnsupportedTokens.Should().BeEmpty();
    }

    [Fact]
    public void A_component_id_that_no_tool_or_document_mentions_is_flagged()
    {
        var report = Stated("Бери `matek-h743-slim` або `matek-f405-wte`.", """{"results":[{"id":"matek-f405-wte"}]}""");

        report.UnsupportedTokens.Should().Equal("matek-h743-slim");
    }

    [Fact]
    public void A_citation_label_and_a_plain_hyphenated_word_are_not_taken_for_component_ids()
    {
        var report = Stated("Це plug-and-play, див. [matek-f405-wte-manual p.3] і 4-in-1.", "x");

        report.UnresolvedCitations.Should().Equal("[matek-f405-wte-manual p.3]");
        report.UnsupportedTokens.Should().BeEmpty();
    }

    [Fact]
    public void Numbers_and_ids_are_not_checked_without_the_stated_texts()
    {
        var report = GroundingCheck.Check("Живлення 99 V, плата matek-h743-slim.", []);

        report.IsClean.Should().BeTrue();
    }
}
