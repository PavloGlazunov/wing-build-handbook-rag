using FluentAssertions;
using WingBuildHandbook.Core.Catalog;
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
    public void Load_RepoCatalog_LoadsAndHasAirframeBatteryAndMotor()
    {
        // Arrange
        var dir = FindRepoDataDir();
        if (dir is null) return; // running outside the repo checkout

        // Act
        var store = CatalogStore.Load(dir);

        // Assert
        store.All.Select(c => c.Type).Should().Contain([ComponentType.Airframe, ComponentType.Battery, ComponentType.Motor]);
        store.Get("zohd-nano-talon")!.WingAreaDm2.Should().Be(23);
        store.Get("li-ion-4s2p-21700")!.NominalCellV.Should().Be(3.6);
    }

    [Fact]
    public void Get_EntriesWrittenFromVendorPages_KeepStatedValuesAndNameTheirSource()
    {
        // Arrange
        var dir = FindRepoDataDir();
        if (dir is null) return;
        var store = CatalogStore.Load(dir);

        // Act
        var h743 = store.Get("matek-h743-wlite")!;
        var f405 = store.Get("matek-f405-wmo")!;
        var walksnail = store.Get("walksnail-avatar-hd-pro-kit")!;
        var hdzero = store.Get("hdzero-freestyle-v2")!;
        var motor = store.Get("sunnysky-x2216-880kv")!;

        // Assert
        h743.UartCount.Should().Be(7);
        f405.InputVoltageMinV.Should().Be(5.4);
        walksnail.VideoSystem.Should().Be(VideoSystem.DigitalHd);
        hdzero.OutputPowerMw.Should().Be(200);
        motor.Kv.Should().Be(880);

        foreach (var id in new[] { "matek-h743-wlite", "matek-f405-vtol", "matek-f405-wmo", "radiomaster-rp3-v2", "betafpv-elrs-nano-915mhz",
                                   "walksnail-avatar-hd-pro-kit", "hdzero-freestyle-v2", "sunnysky-x2216-880kv" })
        {
            var notes = store.Get(id)!.Notes;
            notes.Should().Contain("not verified", id);
            (notes!.Contains("http://") || notes.Contains("https://") || notes.Contains("manufacturer manual")).Should().BeTrue($"{id} names its source");
        }
    }
}
