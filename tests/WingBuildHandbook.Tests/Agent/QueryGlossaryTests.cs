using FluentAssertions;
using WingBuildHandbook.Core.Agent;

namespace WingBuildHandbook.Tests.Agent;

public class QueryGlossaryTests
{
    [Theory]
    [InlineData("Які UART є на F405-WTE", new string[0])]
    [InlineData("куди паяти GPS", new[] { "solder" })]
    [InlineData("Як підключити приймача до польотного контролера", new[] { "connect", "wiring", "receiver", "flight", "controller", "FC" })]
    [InlineData("Розпіновка і падів на платі", new[] { "pinout", "pad" })]
    [InlineData("швидкості звалювання крила", new[] { "speed", "stall", "wing" })]
    [InlineData("з'єднати серво з виходом", new[] { "connect", "wiring", "servo", "output" })]
    public void Terms_InflectedUkrainianWords_FindsEnglishTerms(string text, string[] expected)
    {
        // Arrange

        // Act
        var terms = QueryGlossary.Terms(text);

        // Assert
        terms.Should().Equal(expected);
    }

    [Theory]
    [InlineData("схема пайки GPS", new[] { "connect", "wiring", "solder" })]
    [InlineData("пайка і схеми", new[] { "solder", "connect", "wiring" })]
    [InlineData("що виходить, якщо", new string[0])]
    [InlineData("режисер", new string[0])]
    [InlineData("трубку Піто", new[] { "pitot", "airspeed", "sensor" })]
    public void Terms_EntriesWithShortStem_ListFormsUsersType(string text, string[] expected)
    {
        // Arrange

        // Act
        var terms = QueryGlossary.Terms(text);

        // Assert
        terms.Should().Equal(expected);
    }

    [Theory]
    [InlineData("тх і рх", new[] { "transmitter", "receiver" })]
    [InlineData("теікс та ерікс", new[] { "transmitter", "receiver" })]
    [InlineData("втх на крилі", new[] { "VTX", "wing" })]
    [InlineData("пк з проводкою", new[] { "flight", "controller", "FC", "connect", "wiring" })]
    [InlineData("лед індикатор", new[] { "LED" })]
    [InlineData("резет польотника", new[] { "reset", "flight", "controller", "FC" })]
    [InlineData("двигун", new[] { "motor" })]
    public void Terms_SlangAndTransliterations_AreKnown(string text, string[] expected)
    {
        // Arrange

        // Act
        var terms = QueryGlossary.Terms(text);

        // Assert
        terms.Should().Equal(expected);
    }

    [Fact]
    public void Terms_ShortStem_MatchesWholeWordOnly()
    {
        // Arrange
        const string voltageDropText = "падіння напруги";
        const string padsText = "на пади";

        // Act
        var voltageDropTerms = QueryGlossary.Terms(voltageDropText);
        var padsTerms = QueryGlossary.Terms(padsText);

        // Assert
        voltageDropTerms.Should().Equal("voltage");
        padsTerms.Should().Equal("pad");
    }

    [Fact]
    public void Terms_EnglishText_IsLeftAlone()
    {
        // Arrange
        const string text = "GPS UART pads wiring on the receiver";

        // Act
        var terms = QueryGlossary.Terms(text);
        var expanded = QueryGlossary.Expand(text);

        // Assert
        terms.Should().BeEmpty();
        expanded.Should().Be(text);
    }

    [Fact]
    public void Expand_RepeatedWord_AppendsEachTermOnce()
    {
        // Arrange
        const string text = "приймач і ще один приймач";

        // Act
        var expanded = QueryGlossary.Expand(text);

        // Assert
        expanded.Should().Be("приймач і ще один приймач (receiver)");
    }

    [Fact]
    public void Terms_ApostropheVariants_MatchSameWord()
    {
        // Arrange
        const string asciiApostrophe = "під'єднати";
        const string modifierApostrophe = "підʼєднати";

        // Act
        var asciiTerms = QueryGlossary.Terms(asciiApostrophe);
        var modifierTerms = QueryGlossary.Terms(modifierApostrophe);

        // Assert
        asciiTerms.Should().Equal("connect", "wiring");
        modifierTerms.Should().Equal("connect", "wiring");
    }
}
