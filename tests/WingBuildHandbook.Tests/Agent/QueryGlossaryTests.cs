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
    public void Finds_the_english_terms_of_inflected_ukrainian_words(string text, string[] expected) =>
        QueryGlossary.Terms(text).Should().Equal(expected);

    [Theory]
    [InlineData("схема пайки GPS", new[] { "connect", "wiring", "solder" })]
    [InlineData("пайка і схеми", new[] { "solder", "connect", "wiring" })]
    [InlineData("що виходить, якщо", new string[0])]
    [InlineData("режисер", new string[0])]
    [InlineData("трубку Піто", new[] { "pitot", "airspeed", "sensor" })]
    public void Entries_with_a_short_stem_list_the_forms_users_type(string text, string[] expected) =>
        QueryGlossary.Terms(text).Should().Equal(expected);

    [Theory]
    [InlineData("тх і рх", new[] { "transmitter", "receiver" })]
    [InlineData("теікс та ерікс", new[] { "transmitter", "receiver" })]
    [InlineData("втх на крилі", new[] { "VTX", "wing" })]
    [InlineData("пк з проводкою", new[] { "flight", "controller", "FC", "connect", "wiring" })]
    [InlineData("лед індикатор", new[] { "LED" })]
    [InlineData("резет польотника", new[] { "reset", "flight", "controller", "FC" })]
    [InlineData("двигун", new[] { "motor" })]
    public void Knows_the_slang_and_transliterations_builders_type(string text, string[] expected) =>
        QueryGlossary.Terms(text).Should().Equal(expected);

    [Fact]
    public void A_short_stem_matches_the_whole_word_only()
    {
        QueryGlossary.Terms("падіння напруги").Should().Equal("voltage");
        QueryGlossary.Terms("на пади").Should().Equal("pad");
    }

    [Fact]
    public void English_text_is_left_alone()
    {
        const string text = "GPS UART pads wiring on the receiver";

        QueryGlossary.Terms(text).Should().BeEmpty();
        QueryGlossary.Expand(text).Should().Be(text);
    }

    [Fact]
    public void Expand_appends_each_term_once()
    {
        QueryGlossary.Expand("приймач і ще один приймач").Should().Be("приймач і ще один приймач (receiver)");
    }

    [Fact]
    public void Apostrophe_variants_match_the_same_word()
    {
        QueryGlossary.Terms("під'єднати").Should().Equal("connect", "wiring");
        QueryGlossary.Terms("підʼєднати").Should().Equal("connect", "wiring");
    }
}
