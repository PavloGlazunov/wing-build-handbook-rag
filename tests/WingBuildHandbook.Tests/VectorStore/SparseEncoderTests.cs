using FluentAssertions;
using WingBuildHandbook.Core.VectorStore;

namespace WingBuildHandbook.Tests.VectorStore;

public class SparseEncoderTests
{
    [Fact]
    public void Empty_or_symbol_only_text_has_no_terms()
    {
        SparseEncoder.Encode("").Indices.Should().BeEmpty();
        SparseEncoder.Encode(" -- | ** ").Indices.Should().BeEmpty();
    }

    [Fact]
    public void Terms_are_case_insensitive_and_split_on_non_alphanumerics()
    {
        var a = SparseEncoder.Encode("TX5, rx5 | 4V5");
        var b = SparseEncoder.Encode("tx5 RX5 4v5");

        a.Indices.Should().Equal(b.Indices);
        a.Values.Should().Equal(b.Values);
        a.Indices.Should().HaveCount(3);
    }

    [Fact]
    public void Pad_names_stay_whole_so_TX5_does_not_match_TX6()
    {
        var tx5 = SparseEncoder.Encode("TX5");
        var tx6 = SparseEncoder.Encode("TX6");

        tx5.Indices.Should().NotEqual(tx6.Indices);
    }

    [Fact]
    public void Repeated_term_adds_up_its_weight()
    {
        var encoded = SparseEncoder.Encode("gps gps gps uart");

        encoded.Indices.Should().HaveCount(2);
        encoded.Values.Should().BeEquivalentTo(new[] { 3f, 1f });
    }

    [Fact]
    public void Indices_are_ascending_and_unique_and_match_values_in_length()
    {
        var encoded = SparseEncoder.Encode("uart tx rx 5v bec servo pwm uart");

        encoded.Indices.Should().BeInAscendingOrder().And.OnlyHaveUniqueItems();
        encoded.Values.Should().HaveCount(encoded.Indices.Length);
    }

    [Fact]
    public void Same_term_always_gets_the_same_index_across_calls()
    {
        SparseEncoder.Encode("telemetry").Indices.Should().Equal(SparseEncoder.Encode("telemetry").Indices);
    }

    [Fact]
    public void Non_latin_text_is_tokenized_too()
    {
        SparseEncoder.Encode("Кастомі частоти").Indices.Should().HaveCount(2);
    }

    [Fact]
    public void Hyphenated_part_number_is_a_whole_term_as_well_as_its_parts()
    {
        var encoded = SparseEncoder.Encode("SAM-M10Q-00B");

        encoded.Indices.Should().HaveCount(4);
        encoded.Indices.Should().Contain(SparseEncoder.Encode("sam m10q 00b").Indices, "the parts stay searchable");
    }

    [Fact]
    public void Query_with_the_whole_identifier_shares_a_term_the_parts_alone_do_not()
    {
        var chunk = SparseEncoder.Encode("Connector: SM06B-GHS-TB, 1.27mm pitch");
        var exact = SparseEncoder.Encode("SM06B-GHS-TB");
        var other = SparseEncoder.Encode("SM06B GHS TB");

        exact.Indices.Intersect(chunk.Indices).Should().HaveCount(4);
        other.Indices.Intersect(chunk.Indices).Should().HaveCount(3);
    }

    [Fact]
    public void Underscore_identifier_and_decimal_number_are_whole_terms()
    {
        SparseEncoder.Encode("fw_iterm_throw_limit").Indices.Should().HaveCount(5);
        SparseEncoder.Encode("2.4 GHz").Indices.Should().HaveCount(4); // 2.4, 2, 4, ghz
    }

    [Fact]
    public void Spaced_or_sentence_punctuation_does_not_join_terms()
    {
        SparseEncoder.Encode("pads - TX5").Indices.Should().HaveCount(2);
        SparseEncoder.Encode("one. Two").Indices.Should().HaveCount(2);
        SparseEncoder.Encode("a.b").Indices.Should().HaveCount(2);
    }

    [Fact]
    public void Chain_of_three_runs_yields_parts_and_the_whole_but_not_the_pairs()
    {
        SparseEncoder.Encode("a-b-c").Indices.Should().HaveCount(4);
    }
}
