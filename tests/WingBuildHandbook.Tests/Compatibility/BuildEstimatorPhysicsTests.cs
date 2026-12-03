using FluentAssertions;
using WingBuildHandbook.Core.Catalog;
using WingBuildHandbook.Core.Extraction;
using WingBuildHandbook.Domain.Catalog;
using WingBuildHandbook.Domain.Compatibility;
using static WingBuildHandbook.Tests.Compatibility.TestComponents;

namespace WingBuildHandbook.Tests.Compatibility;

/// <summary>Drag-polar power, round-trip radius with wind and link-limited range. Expected values were computed by hand.</summary>
public class BuildEstimatorPhysicsTests
{
    // 1 kg all-up (500 g airframe + 500 g pack), 860 mm span, 23 dm², cruise 54 km/h = 15 m/s:
    // CL = 0.3095, AR = 3.216, CD = 0.06 + CL²/(π·0.65·AR) = 0.07459, drag 2.364 N, aero power 35.46 W,
    // electrical = aero / 0.5 = 70.93 W, L/D = 4.15.
    private static BuildEstimate OneKg(params PartQty[] extra) =>
        BuildEstimator.Estimate([Airframe(weight: 500).X(), Battery(weight: 500).X(), .. extra], cruiseSpeedKmh: 54);

    [Fact]
    public void Cruise_power_comes_from_the_drag_polar_when_the_airframe_geometry_is_known()
    {
        var estimate = OneKg();

        estimate.PowerModel.Should().Be(PowerModel.Polar);
        estimate.RequiredPowerW.Should().BeApproximately(70.9, 0.2);
        estimate.LiftToDrag.Should().BeApproximately(4.15, 0.02);
        estimate.Assumptions.Should().Contain(a => a.Contains("drag polar", StringComparison.OrdinalIgnoreCase) && a.Contains("0.06") && a.Contains("default"));
    }

    [Fact]
    public void Flight_time_follows_the_polar_power()
    {
        // 115.2 Wh · 0.8 / 70.93 W = 1.299 h
        OneKg().FlightTimeMin.Should().BeApproximately(1.299 * 60, 0.5);
    }

    [Fact]
    public void Airframe_cd0_overrides_the_default()
    {
        var estimate = BuildEstimator.Estimate([Airframe(weight: 500, cd0: 0.04).X(), Battery(weight: 500).X()], cruiseSpeedKmh: 54);

        estimate.RequiredPowerW.Should().BeApproximately(51.9, 0.2);
        estimate.Assumptions.Should().Contain(a => a.Contains("0.04") && a.Contains("catalog"));
    }

    [Fact]
    public void Preset_model_can_be_forced_and_gives_the_old_watts_per_kg()
    {
        var estimate = BuildEstimator.Estimate([Airframe(weight: 500).X(), Battery(weight: 500).X()], powerModel: PowerModel.Preset);

        estimate.PowerModel.Should().Be(PowerModel.Preset);
        estimate.RequiredPowerW.Should().BeApproximately(90, 0.01);
        estimate.LiftToDrag.Should().BeNull();
    }

    [Fact]
    public void Missing_wingspan_falls_back_to_the_preset_and_says_so()
    {
        var estimate = BuildEstimator.Estimate([Airframe(weight: 500, spanMm: null).X(), Battery(weight: 500).X()]);

        estimate.PowerModel.Should().Be(PowerModel.Preset);
        estimate.RequiredPowerW.Should().BeApproximately(90, 0.01);
        estimate.Assumptions.Should().Contain(a => a.Contains("wingspan", StringComparison.OrdinalIgnoreCase) && a.Contains("preset", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Avionics_with_known_current_add_to_cruise_power_at_their_rail_voltage()
    {
        // GPS 0.05 A and RX 0.1 A on 5 V = 0.75 W; VTX 1.0 A straight from the 4S Li-ion pack (14.4 V) = 14.4 W
        var withAvionics = OneKg(Gps().X(), Rx().X(), Vtx(currentA: 1.0).X());

        withAvionics.AvionicsW.Should().BeApproximately(15.15, 0.01);
        // level flight: drag = weight / (L/D), aero power = drag · speed, electrical = aero / 0.5; the extra parts also add weight
        var aeroW = withAvionics.TotalWeightG / 1000 * 9.81 * 15 / withAvionics.LiftToDrag!.Value;
        withAvionics.RequiredPowerW.Should().BeApproximately(aeroW / 0.5 + 15.15, 0.05);
    }

    [Fact]
    public void Servos_do_not_count_as_continuous_avionics_load()
    {
        OneKg(Servo(currentA: 0.6).X(2)).AvionicsW.Should().BeApproximately(0, 1e-9);
    }

    [Fact]
    public void Avionics_with_unknown_current_are_named_in_the_assumptions()
    {
        OneKg(Vtx(currentA: null).X()).Assumptions.Should().Contain(a => a.Contains("VTX") && a.Contains("current", StringComparison.OrdinalIgnoreCase) && a.Contains("not included"));
    }

    [Fact]
    public void A_polar_far_below_the_preset_is_flagged_as_optimistic()
    {
        var estimate = BuildEstimator.Estimate([Airframe(weight: 500, cd0: 0.02).X(), Battery(weight: 500).X()], cruiseSpeedKmh: 54);

        estimate.RequiredPowerW.Should().BeApproximately(32.9, 0.2); // less than half of the 90 W preset
        estimate.Assumptions.Should().Contain(a => a.Contains("optimistic", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Radius_accounts_for_wind_and_a_twenty_percent_reserve()
    {
        // 8000 mAh Li-ion 4S: 115.2 Wh, 61.44 min at 90 W; usable 0.8 · 1.024 h at 30 and 70 km/h legs
        var parts = new[] { Airframe(weight: 500).X(), Battery(weight: 500).X() };

        var calm = BuildEstimator.Estimate(parts, cruiseSpeedKmh: 50, powerModel: PowerModel.Preset);
        var windy = BuildEstimator.Estimate(parts, cruiseSpeedKmh: 50, windKmh: 20, powerModel: PowerModel.Preset);

        calm.RadiusKm.Should().BeApproximately(20.48, 0.05);
        windy.RadiusKm.Should().BeApproximately(17.2, 0.05);
        windy.WindKmh.Should().Be(20);
        windy.Assumptions.Should().Contain(a => a.Contains("20 %") && a.Contains("wind", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Wind_at_cruise_speed_leaves_no_radius_and_says_why()
    {
        var estimate = BuildEstimator.Estimate([Airframe(weight: 500).X(), Battery(weight: 500).X()], cruiseSpeedKmh: 50, windKmh: 50, powerModel: PowerModel.Preset);

        estimate.RadiusKm.Should().BeNull();
        estimate.Assumptions.Should().Contain(a => a.Contains("wind", StringComparison.OrdinalIgnoreCase) && a.Contains("airspeed", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Control_range_uses_the_receiver_band_with_typical_sensitivity_and_default_transmitter_power()
    {
        var estimate = OneKg(Rx(band: FrequencyBand.Band2_4GHz).X());

        estimate.ControlRangeKm.Should().BeApproximately(13.8, 0.1);
        estimate.Assumptions.Should().Contain(a => a.Contains("250 mW") && a.Contains("transmitter", StringComparison.OrdinalIgnoreCase));
        estimate.Assumptions.Should().Contain(a => a.Contains("typical", StringComparison.OrdinalIgnoreCase) && a.Contains("-105"));
    }

    [Fact]
    public void Transmitter_power_and_catalog_sensitivity_replace_the_defaults()
    {
        var parts = new[] { Airframe(weight: 500).X(), Battery(weight: 500).X(), Rx(band: FrequencyBand.Band2_4GHz, sensitivityDbm: -110).X() };

        var estimate = BuildEstimator.Estimate(parts, cruiseSpeedKmh: 54, controlTxPowerMw: 1000);

        // 1000 mW at -105 dBm is 27.58 km; -110 dBm adds 5 dB of budget
        estimate.ControlRangeKm.Should().BeApproximately(27.58 * Math.Pow(10, 5.0 / 20), 0.1);
        estimate.Assumptions.Should().NotContain(a => a.Contains("typical", StringComparison.OrdinalIgnoreCase) && a.Contains("sensitivity"));
    }

    [Fact]
    public void Nine_hundred_mhz_link_reaches_farther_than_two_point_four()
    {
        OneKg(Rx(band: FrequencyBand.Band900MHz).X()).ControlRangeKm.Should().BeApproximately(82.3, 0.3);
    }

    [Fact]
    public void Video_range_comes_from_the_vtx_power_and_band()
    {
        var estimate = OneKg(Vtx(VideoSystem.Analog, powerMw: 800, band: FrequencyBand.Band5_8GHz).X());

        estimate.VideoRangeKm.Should().BeApproximately(1.85, 0.05);
        estimate.Assumptions.Should().Contain(a => a.Contains("video", StringComparison.OrdinalIgnoreCase) && a.Contains("-90"));
    }

    [Fact]
    public void Link_ranges_are_unknown_without_the_data_and_the_assumptions_say_what_is_missing()
    {
        var estimate = OneKg(Vtx(VideoSystem.Analog, powerMw: null, band: FrequencyBand.Band5_8GHz).X());

        estimate.ControlRangeKm.Should().BeNull();
        estimate.VideoRangeKm.Should().BeNull();
        estimate.Assumptions.Should().Contain(a => a.Contains("receiver", StringComparison.OrdinalIgnoreCase) && a.Contains("control link", StringComparison.OrdinalIgnoreCase));
        estimate.Assumptions.Should().Contain(a => a.Contains("VTX", StringComparison.OrdinalIgnoreCase) && a.Contains("video link", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Limiting_factor_is_the_shortest_of_battery_radius_and_the_links()
    {
        var parts = new[] { Airframe(weight: 500).X(), Battery(weight: 500).X() };
        var analogVtx = Vtx(VideoSystem.Analog, powerMw: 800, band: FrequencyBand.Band5_8GHz).X();

        var batteryOnly = BuildEstimator.Estimate(parts, cruiseSpeedKmh: 50, powerModel: PowerModel.Preset);
        var control = BuildEstimator.Estimate([.. parts, Rx(band: FrequencyBand.Band2_4GHz).X()], cruiseSpeedKmh: 50, powerModel: PowerModel.Preset); // 13.8 km < 20.5 km
        var video = BuildEstimator.Estimate([.. parts, Rx(band: FrequencyBand.Band2_4GHz).X(), analogVtx], cruiseSpeedKmh: 50, powerModel: PowerModel.Preset);
        var longLink = BuildEstimator.Estimate([.. parts, Rx(band: FrequencyBand.Band900MHz).X()], cruiseSpeedKmh: 50, powerModel: PowerModel.Preset); // 82 km > 20.5 km

        batteryOnly.LimitingFactor.Should().Be(RangeLimit.Battery);
        control.LimitingFactor.Should().Be(RangeLimit.ControlLink);
        video.LimitingFactor.Should().Be(RangeLimit.VideoLink);
        longLink.LimitingFactor.Should().Be(RangeLimit.Battery);
    }

    [Fact]
    public void Without_a_battery_radius_there_is_no_limiting_factor()
    {
        var estimate = BuildEstimator.Estimate([Airframe(weight: 500).X(), Rx(band: FrequencyBand.Band2_4GHz).X()], cruiseSpeedKmh: 50);

        estimate.RadiusKm.Should().BeNull();
        estimate.ControlRangeKm.Should().NotBeNull();
        estimate.LimitingFactor.Should().BeNull();
    }

    [Fact]
    public void Negative_wind_and_non_positive_transmitter_power_are_rejected()
    {
        var parts = new[] { Airframe(weight: 500).X(), Battery(weight: 500).X() };

        var wind = () => BuildEstimator.Estimate(parts, windKmh: -1);
        var power = () => BuildEstimator.Estimate(parts, controlTxPowerMw: 0);

        wind.Should().Throw<ArgumentOutOfRangeException>();
        power.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Thin_air_raises_stall_speed_and_the_estimate_reports_the_density()
    {
        // 25 °C at 500 m: ρ = 1.115; stall scales with sqrt(1.225 / 1.115) = 1.048
        var parts = new[] { Airframe(weight: 500).X(), Battery(weight: 500).X() };

        var standard = BuildEstimator.Estimate(parts);
        var hotAndHigh = BuildEstimator.Estimate(parts, temperatureC: 25, altitudeM: 500);

        standard.AirDensityKgM3.Should().Be(AeroModel.AirDensity);
        standard.Assumptions.Should().NotContain(a => a.Contains("Air density"));
        hotAndHigh.AirDensityKgM3.Should().BeApproximately(1.115, 0.001);
        hotAndHigh.StallSpeedKmh.Should().BeApproximately(standard.StallSpeedKmh!.Value * 1.048, 0.05);
        hotAndHigh.Assumptions.Should().Contain(a => a.Contains("Air density 1.115") && a.Contains("25 °C") && a.Contains("500 m"));
    }

    [Fact]
    public void Worked_example_in_the_mission_presets_guide_matches_the_code()
    {
        // data/guides/mission-presets.md: 860 g Nano Talon-like build, 23 dm², 860 mm, 4S Li-ion 8000 mAh, LongRange preset
        var parts = new[] { Airframe(weight: 500).X(), Battery(weight: 360).X() };

        var calm = BuildEstimator.Estimate(parts);
        var windy = BuildEstimator.Estimate(parts, windKmh: 20);

        calm.StallSpeedKmh.Should().BeApproximately(27.9, 0.1);
        calm.CruiseSpeedKmh.Should().BeApproximately(39.0, 0.1);
        calm.LiftToDrag.Should().BeApproximately(5.12, 0.02);
        calm.RequiredPowerW.Should().BeApproximately(35.7, 0.2);
        calm.EnergyWh.Should().BeApproximately(115.2, 0.01);
        calm.FlightTimeMin.Should().BeApproximately(155, 1);
        calm.RangeKm.Should().BeApproximately(100.7, 0.5);
        calm.RadiusKm.Should().BeApproximately(40.3, 0.2);
        windy.RadiusKm.Should().BeApproximately(29.7, 0.2);
        calm.Assumptions.Should().Contain(a => a.Contains("optimistic"));
    }
}
