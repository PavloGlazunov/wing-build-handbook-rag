using FluentAssertions;
using WingBuildHandbook.Core.Catalog;
using WingBuildHandbook.Core.Extraction;
using WingBuildHandbook.Domain.Catalog;

namespace WingBuildHandbook.Tests.Catalog;

/// <summary>Guards the hand-written entries in the repository's data/catalog folder.</summary>
public class RepoCatalogTests
{
    internal static string? FindRepoDataDir()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "data", "catalog");
            if (Directory.Exists(candidate)) return candidate;
        }
        return null;
    }

    [Fact]
    public void Repo_catalog_loads_and_has_airframe_battery_and_motor()
    {
        var dir = FindRepoDataDir();
        if (dir is null) return; // running outside the repo checkout

        var store = CatalogStore.Load(dir);

        store.All.Select(c => c.Type).Should().Contain([ComponentType.Airframe, ComponentType.Battery, ComponentType.Motor]);
        store.Get("zohd-nano-talon")!.WingAreaDm2.Should().Be(23);
        store.Get("li-ion-4s2p-21700")!.NominalCellV.Should().Be(3.6);
    }

    [Fact]
    public void Entries_written_from_vendor_pages_keep_what_the_page_states_and_say_where_it_came_from()
    {
        var dir = FindRepoDataDir();
        if (dir is null) return;
        var store = CatalogStore.Load(dir);

        store.Get("matek-h743-wlite")!.UartCount.Should().Be(7);
        store.Get("matek-f405-wmo")!.InputVoltageMinV.Should().Be(5.4);
        store.Get("walksnail-avatar-hd-pro-kit")!.VideoSystem.Should().Be(VideoSystem.DigitalHd);
        store.Get("hdzero-freestyle-v2")!.OutputPowerMw.Should().Be(200);
        store.Get("sunnysky-x2216-880kv")!.Kv.Should().Be(880);

        foreach (var id in new[] { "matek-h743-wlite", "matek-f405-vtol", "matek-f405-wmo", "radiomaster-rp3-v2", "betafpv-elrs-nano-915mhz",
                                   "walksnail-avatar-hd-pro-kit", "hdzero-freestyle-v2", "sunnysky-x2216-880kv" })
        {
            var notes = store.Get(id)!.Notes;
            notes.Should().Contain("not verified", id);
            (notes!.Contains("http://") || notes.Contains("https://") || notes.Contains("manufacturer manual")).Should().BeTrue($"{id} names its source");
        }
    }
}
