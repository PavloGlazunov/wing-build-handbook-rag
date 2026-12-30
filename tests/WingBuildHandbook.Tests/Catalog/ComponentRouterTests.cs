using FluentAssertions;
using WingBuildHandbook.Core.Catalog;
using WingBuildHandbook.Domain.Catalog;

namespace WingBuildHandbook.Tests.Catalog;

public class ComponentRouterTests
{
    private static Component Part(string id, string name) => new() { Id = id, Name = name, Type = ComponentType.FlightController };

    private static readonly ComponentRouter Router = new(
    [
        Part("matek-f405-wte", "Matek Flight Controller F405-WTE"),
        Part("matek-f405-wmo", "Matek Flight Controller F405-WMO"),
        Part("matek-m10-q-5883", "Matek M10Q-5883 Mini GPS Module with Compass"),
        Part("sunnysky-x2216-880kv", "SunnySky X2216 V3 880KV (short shaft)"),
        Part("zohd-nano-talon", "ZOHD Nano Talon"),
        Part("radiomaster-rp3-v2", "RadioMaster RP3 V2 ExpressLRS 2.4GHz Nano Receiver"),
        Part("betafpv-elrs-nano-915mhz", "BETAFPV ELRS Nano Receiver 915MHz"),
        Part("betafpv-superd-elrs-diversity-receiver-915mhz", "SuperD ELRS 915M/868M Diversity Receiver"),
        Part("rush-fpv-max-solo-5-8-g-2-5-w-48-ch", "RUSH MAX SOLO 5.8GHz VTX"),
        Part("sunnysky-x2216-880kv-v2", "SunnySky X2216 V3 880KV 2S"),
    ]);

    [Theory]
    [InlineData("Which pads do I solder the GPS to on the Matek F405-WTE?", "matek-f405-wte")]
    [InlineData("куди паяти GPS на f405 wte", "matek-f405-wte")]
    [InlineData("F405WTE UART list", "matek-f405-wte")]
    [InlineData("pinout of the M10Q-5883", "matek-m10-q-5883")]
    [InlineData("m10q 5883 compass axis", "matek-m10-q-5883")]
    [InlineData("What KV is the X2216 880KV motor?", "sunnysky-x2216-880kv")]
    [InlineData("wing area of the Nano Talon", "zohd-nano-talon")]
    [InlineData("RP3 V2 binding phrase", "radiomaster-rp3-v2")]
    public void Route_QuestionNamingOneComponent_ReturnsThatComponentId(string question, string expected)
    {
        // Arrange
        var router = Router;

        // Act
        var result = router.Route(question);

        // Assert
        result.Should().Be(expected);
    }

    [Theory]
    [InlineData("How to enable GPS in INAV")]
    [InlineData("Which firmware target for an F405 board?")]   // shared model token names no single part
    [InlineData("Compare F405-WTE and F405-WMO UART count")]    // two parts: a filter would hide one
    [InlineData("GPS M10Q-5883 on the F405-WTE")]
    [InlineData("Which 2.4GHz receiver should I use?")]         // a rating is not a part
    [InlineData("best 5.8GHz VTX for a wing")]
    [InlineData("915MHz receiver binding")]
    [InlineData("a 880KV motor on 4S2P")]
    [InlineData("the dartxlerator is not a part")]              // an alias inside a longer word
    [InlineData("rp3")]                                         // too short to be a name
    [InlineData("")]
    public void Route_QuestionNamingNoSingleComponent_ReturnsNull(string question)
    {
        // Arrange
        var router = Router;

        // Act
        var result = router.Route(question);

        // Assert
        result.Should().BeNull();
    }

    [Fact]
    public void Route_TextsSplitAcrossAnAlias_DoesNotJoinEndOfOneTextAndStartOfNext()
    {
        // Arrange
        var router = Router;

        // Act
        var splitAlias = router.Route("pads of the F405", "WTE board");
        var fullAlias = router.Route("пади F405-WTE", "pads of the F405-WTE");

        // Assert
        splitAlias.Should().BeNull();
        fullAlias.Should().Be("matek-f405-wte");
    }

    [Fact]
    public void Route_NameContainedInLongerName_PrefersTheLongerName()
    {
        // Arrange
        var router = new ComponentRouter([Part("matek-f405-wte", "Matek F405-WTE"), Part("matek-f405-wte-v2", "Matek F405-WTE V2")]);

        // Act
        var longer = router.Route("pads of the F405-WTE V2");
        var shorter = router.Route("pads of the F405-WTE");

        // Assert
        longer.Should().Be("matek-f405-wte-v2");
        shorter.Should().Be("matek-f405-wte");
    }

    [Fact]
    public void Route_EveryRepoCatalogComponentNameAndId_ReturnsThatComponentId()
    {
        // Arrange
        var dir = RepoCatalogTests.FindRepoDataDir();
        if (dir is null) return; // running outside the repo checkout

        var store = CatalogStore.Load(dir);
        var router = new ComponentRouter(store.All);

        // Act
        foreach (var component in store.All)
        {
            // Assert
            router.Route($"tell me about {component.Name}").Should().Be(component.Id, component.Id);
            router.Route(component.Id).Should().Be(component.Id, component.Id);
        }
    }

    [Fact]
    public void NamedIds_QuestionNamingSeveralParts_ReturnsEachOnceInOrderOfTheTexts()
    {
        // Arrange
        var router = Router;

        // Act
        var named = router.NamedIds("GPS M10Q-5883 on the F405-WTE", "the F405-WTE with the Nano Talon");

        // Assert
        named.Should().Equal("matek-m10-q-5883", "matek-f405-wte", "zohd-nano-talon");
    }

    [Fact]
    public void NamedIds_NoPartNamed_ReturnsEmpty() =>
        Router.NamedIds("How to enable GPS in INAV").Should().BeEmpty();

    [Theory]
    [InlineData("F405-WTE")]
    [InlineData("f405_wte")]
    [InlineData("M10Q-5883")]
    [InlineData("Matek-F405-WTE")]
    [InlineData("F405-WMO")]
    public void IsName_TokenSpellingAComponentName_IsTrue(string token) =>
        Router.IsName(token).Should().BeTrue();

    [Theory]
    [InlineData("ME6206")]
    [InlineData("SAM-M10Q-00B")]
    [InlineData("TX3000AC")]
    [InlineData("F405")]
    [InlineData("X2216")]
    public void IsName_PartNumberOrSharedOrModelToken_IsFalse(string token) =>
        Router.IsName(token).Should().BeFalse();
}
