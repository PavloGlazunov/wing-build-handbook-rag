using FluentAssertions;
using WingBuildHandbook.Domain.Catalog;
using WingBuildHandbook.Domain.Compatibility;

namespace WingBuildHandbook.Tests.Compatibility;

public class LinkBudgetTests
{
    [Fact]
    public void MaxRangeKm_OneGhzBudgetOfNinetyTwoPointFourFourDb_ReturnsOneKilometre()
    {
        // Arrange
        // 1 W = 30 dBm, receiver at -62.44 dBm → exactly 92.44 dB of budget → 1 km at 1000 MHz
        // Act
        var range = LinkBudget.MaxRangeKm(txPowerMw: 1000, txGainDbi: 0, rxGainDbi: 0, sensitivityDbm: -62.44, frequencyMhz: 1000, fadeMarginDb: 0);

        // Assert
        range.Should().BeApproximately(1.0, 0.001);
    }

    [Fact]
    public void MaxRangeKm_SixMoreDbOfBudget_DoublesRange()
    {
        // Arrange
        var baseline = LinkBudget.MaxRangeKm(100, 0, 0, -100, 2440, 0);

        // Act
        var plus6dB = LinkBudget.MaxRangeKm(100, 0, 0, -106.0206, 2440, 0);

        // Assert
        (plus6dB / baseline).Should().BeApproximately(2.0, 0.001);
    }

    [Fact]
    public void MaxRangeKm_FadeMarginAndAntennaGains_MoveBudgetDecibelForDecibel()
    {
        // Arrange
        var plain = LinkBudget.MaxRangeKm(250, 0, 0, -105, 2440, 0);

        // Act
        var withGainAndMargin = LinkBudget.MaxRangeKm(250, 3, 3, -105, 2440, 6);

        // Assert
        withGainAndMargin.Should().BeApproximately(plain, 1e-9); // +3 +3 −6 = 0
    }

    [Fact]
    public void MaxRangeKm_LowerFrequencyAtSameBudget_ReachesFarther()
    {
        // Arrange
        // Act
        var lowFrequencyRange = LinkBudget.MaxRangeKm(250, 2, 2, -105, 915, 10);
        var highFrequencyRange = LinkBudget.MaxRangeKm(250, 2, 2, -105, 2440, 10);

        // Assert
        lowFrequencyRange.Should().BeGreaterThan(highFrequencyRange);
    }

    [Fact]
    public void MaxRangeKm_TypicalTwoPointFourGhzElrsLink_ReturnsAboutADozenKilometres()
    {
        // Arrange
        // 250 mW (24 dBm) + 2 + 2 dBi − 10 dB margin, sensitivity -105 dBm, 2440 MHz
        // Act
        var range = LinkBudget.MaxRangeKm(250, 2, 2, -105, 2440, 10);

        // Assert
        range.Should().BeApproximately(13.8, 0.1);
    }

    [Theory]
    [InlineData(0, 1000)]
    [InlineData(-5, 1000)]
    [InlineData(100, 0)]
    public void MaxRangeKm_NonPositivePowerOrFrequency_ThrowsArgumentOutOfRangeException(double powerMw, double mhz)
    {
        // Arrange
        // Act
        var act = () => LinkBudget.MaxRangeKm(powerMw, 0, 0, -100, mhz, 0);

        // Assert
        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Theory]
    [InlineData(FrequencyBand.Band900MHz, 915)]
    [InlineData(FrequencyBand.Band2_4GHz, 2440)]
    [InlineData(FrequencyBand.Band5_8GHz, 5800)]
    [InlineData(FrequencyBand.Band1_3GHz, 1280)]
    public void FrequencyMhz_Band_ReturnsCentreFrequency(FrequencyBand band, double mhz)
    {
        // Arrange
        // Act
        var frequency = LinkBudget.FrequencyMhz(band);

        // Assert
        frequency.Should().Be(mhz);
    }

    [Fact]
    public void TypicalSensitivityDbm_ControlAndVideoBandsOnFixedWings_ExistForUsedBands()
    {
        // Arrange
        // Act
        var control900 = LinkBudget.TypicalControlSensitivityDbm(FrequencyBand.Band900MHz);
        var control24 = LinkBudget.TypicalControlSensitivityDbm(FrequencyBand.Band2_4GHz);
        var control58 = LinkBudget.TypicalControlSensitivityDbm(FrequencyBand.Band5_8GHz);
        var video58 = LinkBudget.TypicalVideoSensitivityDbm(FrequencyBand.Band5_8GHz);
        var video13 = LinkBudget.TypicalVideoSensitivityDbm(FrequencyBand.Band1_3GHz);
        var video900 = LinkBudget.TypicalVideoSensitivityDbm(FrequencyBand.Band900MHz);

        // Assert
        control900.Should().BeLessThan(control24!.Value);
        control58.Should().BeNull("5.8 GHz is not a control band");
        video58.Should().NotBeNull();
        video13.Should().NotBeNull();
        video900.Should().BeNull();
    }
}
