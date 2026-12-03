using FluentAssertions;
using WingBuildHandbook.Core.Catalog;
using WingBuildHandbook.Core.Extraction;
using WingBuildHandbook.Domain.Catalog;
using WingBuildHandbook.Domain.Compatibility;
using WingBuildHandbook.Domain.Wiring;
using WingBuildHandbook.Tests.Catalog;

namespace WingBuildHandbook.Tests.Wiring;

/// <summary>Plans a real board from the verified pinouts in data/catalog; the pad names are what the wiring eval cases expect.</summary>
public class RepoWiringTests
{
    [Fact]
    public void Receiver_vtx_and_gps_get_their_own_uarts_on_the_f405_with_the_gps_on_uart5()
    {
        var dir = RepoCatalogTests.FindRepoDataDir();
        if (dir is null) return; // running outside the repo checkout
        var store = CatalogStore.Load(dir);
        var parts = new[] { "matek-f405-wte", "matek-m10-q-5883", "betafpv-superd-elrs-diversity-receiver-915mhz", "akk-ultra-long-range-5-8-g-3-w-80-ch" }
            .Select(id => new PartQty(store.Get(id)!, 1)).ToList();

        var plan = WiringPlanner.Plan(parts);

        string Target(string device, string pin) =>
            plan.Connections.Single(c => c.Device.Contains(device) && c.DevicePin == pin).Target;
        Target("SuperD", "TX").Should().Be("Rx1");
        Target("SuperD", "RX").Should().Be("Tx1");
        Target("M10Q", "TX").Should().Be("Rx5");
        Target("M10Q", "RX").Should().Be("Tx5");
        Target("M10Q", "DA").Should().Be("DA");
        Target("M10Q", "CL").Should().Be("CL");
        Target("AKK", "Smart audio").Should().Be("Tx2");
        Target("AKK", "14-28V input").Should().Be("Battery / PDB");
        plan.Unassigned.Should().BeEmpty();
        plan.Warnings.Should().NotContain(w => w.Contains("not verified", StringComparison.OrdinalIgnoreCase));
    }
}
