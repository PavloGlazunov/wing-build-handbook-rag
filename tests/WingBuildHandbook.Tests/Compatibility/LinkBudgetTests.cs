using FluentAssertions;
using WingBuildHandbook.Core.Catalog;
using WingBuildHandbook.Core.Extraction;
using WingBuildHandbook.Domain.Catalog;
using WingBuildHandbook.Domain.Compatibility;

namespace WingBuildHandbook.Tests.Compatibility;

public class LinkBudgetTests
{
    [Fact]
    public void Free_space_loss_of_one_km_at_one_ghz_is_92_44_db()
    {
        // 1 W = 30 dBm, receiver at -62.44 dBm → exactly 92.44 dB of budget → 1 km at 1000 MHz
        LinkBudget.MaxRangeKm(txPowerMw: 1000, txGainDbi: 0, rxGainDbi: 0, sensitivityDbm: -62.44, frequencyMhz: 1000, fadeMarginDb: 0)
            .Should().BeApproximately(1.0, 0.001);
    }

    [Fact]
    public void Six_more_db_of_budget_doubles_the_range()
    {
        var baseline = LinkBudget.MaxRangeKm(100, 0, 0, -100, 2440, 0);
        var plus6dB = LinkBudget.MaxRangeKm(100, 0, 0, -106.0206, 2440, 0);

        (plus6dB / baseline).Should().BeApproximately(2.0, 0.001);
    }

    [Fact]
    public void Fade_margin_and_antenna_gains_move_the_budget_decibel_for_decibel()
    {
        var plain = LinkBudget.MaxRangeKm(250, 0, 0, -105, 2440, 0);
        var withGainAndMargin = LinkBudget.MaxRangeKm(250, 3, 3, -105, 2440, 6);

        withGainAndMargin.Should().BeApproximately(plain, 1e-9); // +3 +3 −6 = 0
    }

    [Fact]
    public void Lower_frequency_reaches_farther_at_the_same_budget()
    {
        LinkBudget.MaxRangeKm(250, 2, 2, -105, 915, 10).Should().BeGreaterThan(LinkBudget.MaxRangeKm(250, 2, 2, -105, 2440, 10));
    }

    [Fact]
    public void Typical_two_point_four_ghz_elrs_link_is_a_dozen_kilometres_in_free_space()
    {
        // 250 mW (24 dBm) + 2 + 2 dBi − 10 dB margin, sensitivity -105 dBm, 2440 MHz
        LinkBudget.MaxRangeKm(250, 2, 2, -105, 2440, 10).Should().BeApproximately(13.8, 0.1);
    }

    [Theory]
    [InlineData(0, 1000)]
    [InlineData(-5, 1000)]
    [InlineData(100, 0)]
    public void Non_positive_power_or_frequency_is_rejected(double powerMw, double mhz)
    {
        var act = () => LinkBudget.MaxRangeKm(powerMw, 0, 0, -100, mhz, 0);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Theory]
    [InlineData(FrequencyBand.Band900MHz, 915)]
    [InlineData(FrequencyBand.Band2_4GHz, 2440)]
    [InlineData(FrequencyBand.Band5_8GHz, 5800)]
    [InlineData(FrequencyBand.Band1_3GHz, 1280)]
    public void Each_band_has_a_centre_frequency(FrequencyBand band, double mhz) =>
        LinkBudget.FrequencyMhz(band).Should().Be(mhz);

    [Fact]
    public void Typical_sensitivities_exist_for_the_control_and_video_bands_used_on_fixed_wings()
    {
        LinkBudget.TypicalControlSensitivityDbm(FrequencyBand.Band900MHz).Should().BeLessThan(LinkBudget.TypicalControlSensitivityDbm(FrequencyBand.Band2_4GHz)!.Value);
        LinkBudget.TypicalControlSensitivityDbm(FrequencyBand.Band5_8GHz).Should().BeNull("5.8 GHz is not a control band");
        LinkBudget.TypicalVideoSensitivityDbm(FrequencyBand.Band5_8GHz).Should().NotBeNull();
        LinkBudget.TypicalVideoSensitivityDbm(FrequencyBand.Band1_3GHz).Should().NotBeNull();
        LinkBudget.TypicalVideoSensitivityDbm(FrequencyBand.Band900MHz).Should().BeNull();
    }
}
