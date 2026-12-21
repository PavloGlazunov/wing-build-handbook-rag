using FluentAssertions;
using WingBuildHandbook.Core.VectorStore;

namespace WingBuildHandbook.Tests.VectorStore;

public class SparseEncoderTests
{
    [Fact]
    public void Encode_EmptyOrSymbolOnlyText_HasNoTerms()
    {
        // Arrange
        const string empty = "";
        const string symbolsOnly = " -- | ** ";

        // Act
        var fromEmpty = SparseEncoder.Encode(empty);
        var fromSymbols = SparseEncoder.Encode(symbolsOnly);

        // Assert
        fromEmpty.Indices.Should().BeEmpty();
        fromSymbols.Indices.Should().BeEmpty();
    }

    [Fact]
    public void Encode_MixedCaseAndPunctuation_IsCaseInsensitiveAndSplitsOnNonAlphanumerics()
    {
        // Arrange
        const string upper = "TX5, rx5 | 4V5";
        const string lower = "tx5 RX5 4v5";

        // Act
        var a = SparseEncoder.Encode(upper);
        var b = SparseEncoder.Encode(lower);

        // Assert
        a.Indices.Should().Equal(b.Indices);
        a.Values.Should().Equal(b.Values);
        a.Indices.Should().HaveCount(3);
    }

    [Fact]
    public void Encode_Tx5AndTx6_KeepsPadNamesWholeSoTheyDoNotMatch()
    {
        // Arrange
        const string pad5 = "TX5";
        const string pad6 = "TX6";

        // Act
        var tx5 = SparseEncoder.Encode(pad5);
        var tx6 = SparseEncoder.Encode(pad6);

        // Assert
        tx5.Indices.Should().NotEqual(tx6.Indices);
    }

    [Fact]
    public void Encode_RepeatedTerm_AddsUpItsWeight()
    {
        // Arrange
        const string text = "gps gps gps uart";

        // Act
        var encoded = SparseEncoder.Encode(text);

        // Assert
        encoded.Indices.Should().HaveCount(2);
        encoded.Values.Should().BeEquivalentTo([3f, 1f]);
    }

    [Fact]
    public void Encode_TextWithRepeatedTerm_ReturnsAscendingUniqueIndicesMatchingValuesInLength()
    {
        // Arrange
        const string text = "uart tx rx 5v bec servo pwm uart";

        // Act
        var encoded = SparseEncoder.Encode(text);

        // Assert
        encoded.Indices.Should().BeInAscendingOrder().And.OnlyHaveUniqueItems();
        encoded.Values.Should().HaveCount(encoded.Indices.Length);
    }

    [Fact]
    public void Encode_SameTermTwice_ReturnsSameIndexAcrossCalls()
    {
        // Arrange
        const string text = "telemetry";

        // Act
        var first = SparseEncoder.Encode(text);
        var second = SparseEncoder.Encode(text);

        // Assert
        first.Indices.Should().Equal(second.Indices);
    }

    [Fact]
    public void Encode_NonLatinText_TokenizesIt()
    {
        // Arrange
        const string text = "Кастомі частоти";

        // Act
        var encoded = SparseEncoder.Encode(text);

        // Assert
        encoded.Indices.Should().HaveCount(2);
    }

    [Fact]
    public void Encode_HyphenatedPartNumber_YieldsWholeTermAsWellAsItsParts()
    {
        // Arrange
        const string text = "SAM-M10Q-00B";

        // Act
        var encoded = SparseEncoder.Encode(text);

        // Assert
        encoded.Indices.Should().HaveCount(4);
        encoded.Indices.Should().Contain(SparseEncoder.Encode("sam m10q 00b").Indices, "the parts stay searchable");
    }

    [Fact]
    public void Encode_QueryWithWholeIdentifier_SharesTermThePartsAloneDoNot()
    {
        // Arrange
        var chunk = SparseEncoder.Encode("Connector: SM06B-GHS-TB, 1.27mm pitch");

        // Act
        var exact = SparseEncoder.Encode("SM06B-GHS-TB");
        var other = SparseEncoder.Encode("SM06B GHS TB");

        // Assert
        exact.Indices.Intersect(chunk.Indices).Should().HaveCount(4);
        other.Indices.Intersect(chunk.Indices).Should().HaveCount(3);
    }

    [Fact]
    public void Encode_UnderscoreIdentifierAndDecimalNumber_KeepsThemAsWholeTerms()
    {
        // Arrange
        const string identifier = "fw_iterm_throw_limit";
        const string decimalNumber = "2.4 GHz";

        // Act
        var fromIdentifier = SparseEncoder.Encode(identifier);
        var fromDecimal = SparseEncoder.Encode(decimalNumber);

        // Assert
        fromIdentifier.Indices.Should().HaveCount(5);
        fromDecimal.Indices.Should().HaveCount(4); // 2.4, 2, 4, ghz
    }

    [Fact]
    public void Encode_SpacedOrSentencePunctuation_DoesNotJoinTerms()
    {
        // Arrange
        const string spacedDash = "pads - TX5";
        const string sentenceDot = "one. Two";
        const string bareDot = "a.b";

        // Act
        var fromDash = SparseEncoder.Encode(spacedDash);
        var fromSentence = SparseEncoder.Encode(sentenceDot);
        var fromBareDot = SparseEncoder.Encode(bareDot);

        // Assert
        fromDash.Indices.Should().HaveCount(2);
        fromSentence.Indices.Should().HaveCount(2);
        fromBareDot.Indices.Should().HaveCount(2);
    }

    [Fact]
    public void Encode_ChainOfThreeRuns_YieldsPartsAndWholeButNotThePairs()
    {
        // Arrange
        const string text = "a-b-c";

        // Act
        var encoded = SparseEncoder.Encode(text);

        // Assert
        encoded.Indices.Should().HaveCount(4);
    }
}
