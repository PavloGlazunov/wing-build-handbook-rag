using FluentAssertions;
using WingBuildHandbook.Core.Catalog;
using WingBuildHandbook.Core.Extraction;
using WingBuildHandbook.Domain.Catalog;
using WingBuildHandbook.Domain.Compatibility;
using static WingBuildHandbook.Tests.Compatibility.TestComponents;

namespace WingBuildHandbook.Tests.Compatibility;

public class BuildEstimatorTests
{
    [Fact]
    public void Mission_presets_have_the_documented_coefficients()
    {
        MissionPresets.Get(MissionPreset.LongRange).Should().Be(new MissionCoefficients(1.4, 0.35, 90));
        MissionPresets.Get(MissionPreset.Trainer).Should().Be(new MissionCoefficients(1.5, 0.5, 130));
        MissionPresets.Get(MissionPreset.Sport).Should().Be(new MissionCoefficients(2.0, 0.8, 200));
        MissionPresets.Get(MissionPreset.Glider).Should().Be(new MissionCoefficients(1.3, 0.3, 70));
        MissionPresets.Get(MissionPreset.Racer).Should().Be(new MissionCoefficients(3.0, 1.2, 350));
    }

    [Fact]
    public void Nano_talon_like_stall_speed_follows_wing_loading()
    {
        // AUW 860 g on 23 dm² with Cl 1.0 → v = sqrt(2·m·g / (ρ·S·Cl)) = 7.74 m/s ≈ 27.9 km/h
        var estimate = BuildEstimator.Estimate([Airframe(weight: 500).X(), Battery(weight: 360).X()]);

        estimate.TotalWeightG.Should().Be(860);
        estimate.WingLoadingGdm2.Should().BeApproximately(37.4, 0.1);
        estimate.StallSpeedKmh.Should().BeApproximately(27.9, 0.3);
    }

    [Fact]
    public void Cruise_defaults_to_preset_ratio_times_stall()
    {
        var estimate = BuildEstimator.Estimate([Airframe(preset: MissionPreset.LongRange).X(), Battery(weight: 360).X()]);

        estimate.CruiseSpeedKmh.Should().BeApproximately(estimate.StallSpeedKmh!.Value * 1.4, 0.1);
    }

    [Fact]
    public void Explicit_cruise_speed_overrides_preset()
    {
        var estimate = BuildEstimator.Estimate([Airframe().X(), Battery().X()], cruiseSpeedKmh: 60);

        estimate.CruiseSpeedKmh.Should().Be(60);
        estimate.Assumptions.Should().Contain(a => a.Contains("60"));
    }

    [Fact]
    public void Required_power_and_thrust_use_preset_per_kg()
    {
        var estimate = BuildEstimator.Estimate([Airframe(weight: 500).X(), Battery(weight: 500).X()], preset: MissionPreset.LongRange, powerModel: PowerModel.Preset);

        estimate.TotalWeightG.Should().Be(1000);
        estimate.RequiredPowerW.Should().BeApproximately(90, 0.01);
        estimate.RequiredThrustG.Should().BeApproximately(350, 0.01);
    }

    [Fact]
    public void Preset_argument_overrides_airframe_preset_and_default_is_recorded()
    {
        var parts = new[] { Airframe(weight: 500, preset: MissionPreset.Glider).X(), Battery(weight: 500).X() };

        BuildEstimator.Estimate(parts, preset: MissionPreset.Racer, powerModel: PowerModel.Preset).RequiredPowerW.Should().BeApproximately(350, 0.01);
        BuildEstimator.Estimate(parts, powerModel: PowerModel.Preset).RequiredPowerW.Should().BeApproximately(70, 0.01);

        var noPreset = BuildEstimator.Estimate([Airframe(weight: 500, preset: null).X(), Battery(weight: 500).X()], powerModel: PowerModel.Preset);
        noPreset.RequiredPowerW.Should().BeApproximately(90, 0.01);
        noPreset.Assumptions.Should().Contain(a => a.Contains("LongRange"));
    }

    [Fact]
    public void Flight_time_and_range_come_from_battery_energy()
    {
        // 8000 mAh · 4 · 3.6 V = 115.2 Wh; usable 80 % = 92.16 Wh; at 90 W → 1.024 h = 61.44 min
        var estimate = BuildEstimator.Estimate([Airframe(weight: 500).X(), Battery(weight: 500).X()], preset: MissionPreset.LongRange, cruiseSpeedKmh: 50, powerModel: PowerModel.Preset);

        estimate.EnergyWh.Should().BeApproximately(115.2, 0.01);
        estimate.CruiseCurrentA.Should().BeApproximately(90 / 14.4, 0.01);
        estimate.FlightTimeMin.Should().BeApproximately(61.44, 0.05);
        estimate.RangeKm.Should().BeApproximately(1.024 * 50, 0.05);
    }

    [Theory]
    [InlineData(1800.0, MotorCheck.Ok)]
    [InlineData(360.0, MotorCheck.Marginal)]      // 0.94 × required 385 g
    [InlineData(200.0, MotorCheck.Insufficient)]
    [InlineData(null, MotorCheck.Unknown)]
    public void Motor_check_compares_thrust_with_required(double? thrust, MotorCheck expected)
    {
        var parts = new[] { Airframe(weight: 500).X(), Battery(weight: 500).X(), Motor(thrust: thrust, weight: 100).X() };

        var estimate = BuildEstimator.Estimate(parts, preset: MissionPreset.LongRange);

        estimate.RequiredThrustG.Should().BeApproximately(385, 0.01);
        estimate.MotorCheck.Should().Be(expected);
    }

    [Fact]
    public void Payload_adds_to_weight_and_margin_uses_mtow()
    {
        var estimate = BuildEstimator.Estimate([Airframe(mtow: 1100, weight: 500).X(), Battery(weight: 300).X()], payloadG: 100);

        estimate.TotalWeightG.Should().Be(900);
        estimate.PayloadMarginG.Should().Be(200);
    }

    [Fact]
    public void Without_airframe_only_weight_and_energy_are_known()
    {
        var estimate = BuildEstimator.Estimate([Fc().X(), Battery(weight: 500).X()]);

        estimate.TotalWeightG.Should().Be(510);
        estimate.EnergyWh.Should().BeApproximately(115.2, 0.01);
        estimate.StallSpeedKmh.Should().BeNull();
        estimate.CruiseSpeedKmh.Should().BeNull();
        estimate.RangeKm.Should().BeNull();
        estimate.MotorCheck.Should().Be(MotorCheck.Unknown);
        estimate.Assumptions.Should().Contain(a => a.Contains("no airframe", StringComparison.OrdinalIgnoreCase));
        estimate.VerificationHint.Should().BeNull();
    }

    [Fact]
    public void Without_battery_energy_and_range_are_unknown()
    {
        var estimate = BuildEstimator.Estimate([Airframe(weight: 500).X(), Fc().X()]);

        estimate.StallSpeedKmh.Should().NotBeNull();
        estimate.EnergyWh.Should().BeNull();
        estimate.FlightTimeMin.Should().BeNull();
        estimate.Assumptions.Should().Contain(a => a.Contains("no battery", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Verification_hint_contains_auw_wingspan_and_cells()
    {
        var estimate = BuildEstimator.Estimate([Airframe(weight: 500).X(), Battery(cells: 4, weight: 360).X()]);

        estimate.VerificationHint.Should().Contain("860").And.Contain("860 mm").And.Contain("4S").And.Contain("propeller calculator");
    }

    [Fact]
    public void Zero_all_up_weight_gives_unknown_motor_check_not_ok()
    {
        var airframe = new Component { Id = "w", Name = "Wing", Type = ComponentType.Airframe, WingAreaDm2 = 23, MaxTakeoffWeightG = 1000 };

        var estimate = BuildEstimator.Estimate([airframe.X(), Motor(thrust: 1800, weight: 100).X()]);

        estimate.TotalWeightG.Should().Be(100);
        estimate.MotorCheck.Should().Be(MotorCheck.Ok);

        var weightless = BuildEstimator.Estimate([airframe.X(), new Component { Id = "m", Name = "M", Type = ComponentType.Motor, MaxThrustG = 1800 }.X()]);
        weightless.TotalWeightG.Should().Be(0);
        weightless.RequiredThrustG.Should().BeNull();
        weightless.StallSpeedKmh.Should().BeNull();
        weightless.MotorCheck.Should().Be(MotorCheck.Unknown);
        weightless.Assumptions.Should().Contain(a => a.Contains("all-up weight", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Unknown_part_weight_is_reported_not_silently_dropped()
    {
        var estimate = BuildEstimator.Estimate([Airframe(weight: 500).X(), new Component { Id = "x", Name = "Mystery", Type = ComponentType.Other }.X()]);

        estimate.TotalWeightG.Should().Be(500);
        estimate.Assumptions.Should().Contain(a => a.Contains("Mystery"));
    }
}
