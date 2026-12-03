using FluentAssertions;
using WingBuildHandbook.Core.Catalog;
using WingBuildHandbook.Core.Extraction;
using WingBuildHandbook.Domain.Catalog;

namespace WingBuildHandbook.Tests.Catalog;

public class ComponentQueryTests
{
    private static readonly CatalogStore Store = CatalogStore.Load(CatalogStoreTests.TestCatalogDir);

    private static IEnumerable<string> Ids(ComponentQuery q) => Store.Find(q).Select(c => c.Id);

    [Fact]
    public void Find_by_type_only() =>
        Ids(new ComponentQuery(ComponentType.Gps)).Should().Equal("matek-m10q-5883");

    [Fact]
    public void Find_name_contains_is_case_insensitive() =>
        Ids(new ComponentQuery(ComponentType.FlightController, NameContains: "f405")).Should().Equal("matek-f405-wte");

    [Fact]
    public void Find_name_contains_also_matches_id() =>
        Ids(new ComponentQuery(ComponentType.Receiver, NameContains: "elrs-900")).Should().Equal("betafpv-elrs-900-rx");

    [Fact]
    public void Find_cells_within_range_and_null_bounds_pass()
    {
        Ids(new ComponentQuery(ComponentType.Vtx, Cells: 4)).Should().Equal("walksnail-avatar-vtx");
        Ids(new ComponentQuery(ComponentType.Vtx, Cells: 8)).Should().BeEmpty();
        Ids(new ComponentQuery(ComponentType.Gps, Cells: 4)).Should().Equal("matek-m10q-5883"); // no bounds → passes
    }

    [Fact]
    public void Find_protocol_matches_any_listed_protocol_case_insensitively()
    {
        Ids(new ComponentQuery(ComponentType.FlightController, Protocol: "crsf")).Should().Equal("matek-f405-wte");
        Ids(new ComponentQuery(ComponentType.FlightController, Protocol: "Ghost")).Should().BeEmpty();
    }

    [Fact]
    public void Find_filters_by_video_system_frequency_and_weight()
    {
        Ids(new ComponentQuery(ComponentType.Vtx, VideoSystem: VideoSystem.DigitalHd)).Should().Equal("walksnail-avatar-vtx");
        Ids(new ComponentQuery(ComponentType.Vtx, VideoSystem: VideoSystem.Analog)).Should().BeEmpty();
        Ids(new ComponentQuery(ComponentType.Receiver, FrequencyBand: FrequencyBand.Band900MHz)).Should().Equal("betafpv-elrs-900-rx");
        Ids(new ComponentQuery(ComponentType.Vtx, MaxWeightGrams: 20)).Should().BeEmpty();
        Ids(new ComponentQuery(ComponentType.Vtx, MaxWeightGrams: 40)).Should().Equal("walksnail-avatar-vtx");
    }

    [Fact]
    public void Find_combines_filters_with_and() =>
        Ids(new ComponentQuery(ComponentType.Receiver, NameContains: "betafpv", FrequencyBand: FrequencyBand.Band2_4GHz)).Should().BeEmpty();

    [Fact]
    public void Find_results_are_sorted_by_name() =>
        Store.Find(new ComponentQuery(ComponentType.Gps)).Should().BeInAscendingOrder(c => c.Name);
}
