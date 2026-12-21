using FluentAssertions;
using WingBuildHandbook.Core.Catalog;
using WingBuildHandbook.Domain.Catalog;

namespace WingBuildHandbook.Tests.Catalog;

public class ComponentQueryTests
{
    private static readonly CatalogStore Store = CatalogStore.Load(CatalogStoreTests.TestCatalogDir);

    private static IEnumerable<string> Ids(ComponentQuery q) => Store.Find(q).Select(c => c.Id);

    [Fact]
    public void Find_TypeOnly_ReturnsComponentsOfThatType()
    {
        // Arrange
        var query = new ComponentQuery(ComponentType.Gps);

        // Act
        var ids = Ids(query);

        // Assert
        ids.Should().Equal("matek-m10q-5883");
    }

    [Fact]
    public void Find_LowercaseNameContains_MatchesCaseInsensitively()
    {
        // Arrange
        var query = new ComponentQuery(ComponentType.FlightController, NameContains: "f405");

        // Act
        var ids = Ids(query);

        // Assert
        ids.Should().Equal("matek-f405-wte");
    }

    [Fact]
    public void Find_NameContainsMatchingIdOnly_MatchesComponentId()
    {
        // Arrange
        var query = new ComponentQuery(ComponentType.Receiver, NameContains: "elrs-900");

        // Act
        var ids = Ids(query);

        // Assert
        ids.Should().Equal("betafpv-elrs-900-rx");
    }

    [Fact]
    public void Find_CellsWithinRangeAndNullBounds_PassesFilter()
    {
        // Arrange
        var withinRange = new ComponentQuery(ComponentType.Vtx, Cells: 4);
        var outOfRange = new ComponentQuery(ComponentType.Vtx, Cells: 8);
        var noBounds = new ComponentQuery(ComponentType.Gps, Cells: 4);

        // Act
        var withinRangeIds = Ids(withinRange);
        var outOfRangeIds = Ids(outOfRange);
        var noBoundsIds = Ids(noBounds);

        // Assert
        withinRangeIds.Should().Equal("walksnail-avatar-vtx");
        outOfRangeIds.Should().BeEmpty();
        noBoundsIds.Should().Equal("matek-m10q-5883"); // no bounds → passes
    }

    [Fact]
    public void Find_Protocol_MatchesAnyListedProtocolCaseInsensitively()
    {
        // Arrange
        var listedProtocol = new ComponentQuery(ComponentType.FlightController, Protocol: "crsf");
        var unlistedProtocol = new ComponentQuery(ComponentType.FlightController, Protocol: "Ghost");

        // Act
        var listedIds = Ids(listedProtocol);
        var unlistedIds = Ids(unlistedProtocol);

        // Assert
        listedIds.Should().Equal("matek-f405-wte");
        unlistedIds.Should().BeEmpty();
    }

    [Fact]
    public void Find_VideoSystemFrequencyAndWeightFilters_ReturnsMatchingComponents()
    {
        // Arrange
        var digital = new ComponentQuery(ComponentType.Vtx, VideoSystem: VideoSystem.DigitalHd);
        var analog = new ComponentQuery(ComponentType.Vtx, VideoSystem: VideoSystem.Analog);
        var band900 = new ComponentQuery(ComponentType.Receiver, FrequencyBand: FrequencyBand.Band900MHz);
        var maxWeight20 = new ComponentQuery(ComponentType.Vtx, MaxWeightGrams: 20);
        var maxWeight40 = new ComponentQuery(ComponentType.Vtx, MaxWeightGrams: 40);

        // Act
        var digitalIds = Ids(digital);
        var analogIds = Ids(analog);
        var band900Ids = Ids(band900);
        var maxWeight20Ids = Ids(maxWeight20);
        var maxWeight40Ids = Ids(maxWeight40);

        // Assert
        digitalIds.Should().Equal("walksnail-avatar-vtx");
        analogIds.Should().BeEmpty();
        band900Ids.Should().Equal("betafpv-elrs-900-rx");
        maxWeight20Ids.Should().BeEmpty();
        maxWeight40Ids.Should().Equal("walksnail-avatar-vtx");
    }

    [Fact]
    public void Find_MultipleFilters_CombinesThemWithAnd()
    {
        // Arrange
        var query = new ComponentQuery(ComponentType.Receiver, NameContains: "betafpv", FrequencyBand: FrequencyBand.Band2_4GHz);

        // Act
        var ids = Ids(query);

        // Assert
        ids.Should().BeEmpty();
    }

    [Fact]
    public void Find_AnyQuery_ReturnsResultsSortedByName()
    {
        // Arrange
        var query = new ComponentQuery(ComponentType.Gps);

        // Act
        var components = Store.Find(query);

        // Assert
        components.Should().BeInAscendingOrder(c => c.Name);
    }
}
