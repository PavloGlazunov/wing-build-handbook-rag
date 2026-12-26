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
    public void EncodeDocument_SameTermsAsEncode_OnlyTheWeightsDiffer()
    {
        // Arrange
        const string text = "gps gps gps uart SAM-M10Q-00B";

        // Act
        var query = SparseEncoder.Encode(text);
        var document = SparseEncoder.EncodeDocument(text);

        // Assert
        document.Indices.Should().Equal(query.Indices);
        document.Values.Should().NotEqual(query.Values);
    }

    [Fact]
    public void EncodeDocument_AverageLengthChunk_WeighsATermByTheSaturatingFormula()
    {
        // Arrange: length == averageLength, so the length factor is 1 and tf·(k1+1)/(tf+k1).
        const string text = "gps gps uart rx";

        // Act
        var encoded = SparseEncoder.EncodeDocument(text, averageLength: 4f);

        // Assert
        var gps = 2f * (SparseEncoder.K1 + 1f) / (2f + SparseEncoder.K1);
        var uart = 1f * (SparseEncoder.K1 + 1f) / (1f + SparseEncoder.K1);
        var weights = encoded.Values.OrderBy(v => v).ToArray(); // indices follow the term hashes, so order by value
        weights.Should().HaveCount(3);
        weights[0].Should().BeApproximately(uart, 1e-5f);
        weights[1].Should().BeApproximately(uart, 1e-5f);
        weights[2].Should().BeApproximately(gps, 1e-5f);
    }

    [Fact]
    public void EncodeDocument_RepeatedTerm_SaturatesInsteadOfGrowingLinearly()
    {
        // Arrange
        var once = SparseEncoder.EncodeDocument("gps");
        var tenTimes = SparseEncoder.EncodeDocument(string.Join(' ', Enumerable.Repeat("gps", 10)));

        // Act
        var ratio = tenTimes.Values[0] / once.Values[0];

        // Assert
        ratio.Should().BeGreaterThan(1f).And.BeLessThan(10f);
    }

    [Fact]
    public void EncodeDocument_ChainedIdentifier_DoesNotLengthenTheChunk()
    {
        // Arrange: the same five runs; only the joined form adds a whole-identifier term.
        var joined = SparseEncoder.EncodeDocument("gps uart SAM-M10Q-00B");
        var spaced = SparseEncoder.EncodeDocument("gps uart SAM M10Q 00B");
        var gps = SparseEncoder.Encode("gps").Indices[0];

        // Act
        var joinedWeight = joined.Values[Array.IndexOf(joined.Indices, gps)];
        var spacedWeight = spaced.Values[Array.IndexOf(spaced.Indices, gps)];

        // Assert
        joinedWeight.Should().Be(spacedWeight);
    }

    [Fact]
    public void EncodeDocument_SameTermInALongerChunk_WeighsLess()
    {
        // Arrange
        var shortChunk = SparseEncoder.EncodeDocument("uart gps");
        var longChunk = SparseEncoder.EncodeDocument("uart gps " + string.Join(' ', Enumerable.Range(0, 400).Select(i => "w" + i)));

        // Act
        var short1 = shortChunk.Values[Array.IndexOf(shortChunk.Indices, SparseEncoder.Encode("uart").Indices[0])];
        var long1 = longChunk.Values[Array.IndexOf(longChunk.Indices, SparseEncoder.Encode("uart").Indices[0])];

        // Assert
        long1.Should().BeLessThan(short1);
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
