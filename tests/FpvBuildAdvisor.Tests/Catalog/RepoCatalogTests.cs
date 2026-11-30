using FluentAssertions;
using FpvBuildAdvisor.Core.Catalog;

namespace FpvBuildAdvisor.Tests.Catalog;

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
}
