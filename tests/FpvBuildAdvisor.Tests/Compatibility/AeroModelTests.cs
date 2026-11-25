using FluentAssertions;
using FpvBuildAdvisor.Core.Compatibility;

namespace FpvBuildAdvisor.Tests.Compatibility;

public class AeroModelTests
{
    // 1 kg, 15 m/s, 0.25 m² wing, 1 m span (aspect ratio 4), CD0 0.05, Oswald 0.8:
    // CL = 2·9.81 / (1.225·15²·0.25) = 0.2847; CD = 0.05 + CL² / (π·0.8·4) = 0.05807
    // drag = ½·ρ·V²·S·CD = 2.0 N; power = drag · V = 30 W; L/D = 4.90
    private static AeroPoint Reference() => AeroModel.Cruise(massKg: 1, speedMs: 15, wingspanM: 1.0, wingAreaM2: 0.25, cd0: 0.05, oswald: 0.8);

    [Fact]
    public void Lift_coefficient_balances_weight_at_the_given_speed() =>
        AeroModel.LiftCoefficient(massKg: 1, speedMs: 15, wingAreaM2: 0.25).Should().BeApproximately(0.2847, 0.0005);

    [Fact]
    public void Aspect_ratio_is_span_squared_over_area() =>
        AeroModel.AspectRatio(wingspanM: 1.0, wingAreaM2: 0.25).Should().Be(4);

    [Fact]
    public void Drag_coefficient_adds_induced_drag_to_parasitic_drag() =>
        AeroModel.DragCoefficient(cl: 0.2847, cd0: 0.05, aspectRatio: 4, oswald: 0.8).Should().BeApproximately(0.05807, 0.00005);

    [Fact]
    public void Cruise_point_matches_the_hand_calculation()
    {
        var point = Reference();

        point.Cl.Should().BeApproximately(0.2847, 0.0005);
        point.Cd.Should().BeApproximately(0.05807, 0.0001);
        point.DragN.Should().BeApproximately(2.0, 0.01);
        point.AeroPowerW.Should().BeApproximately(30.0, 0.1);
        point.LiftToDrag.Should().BeApproximately(4.90, 0.01);
    }

    [Fact]
    public void Power_is_drag_times_speed()
    {
        var point = Reference();

        point.AeroPowerW.Should().BeApproximately(point.DragN * 15, 1e-9);
    }

    [Fact]
    public void A_slimmer_wing_of_equal_area_pays_more_induced_drag()
    {
        var slim = AeroModel.Cruise(1, 15, wingspanM: 0.5, wingAreaM2: 0.25, cd0: 0.05, oswald: 0.8);

        slim.AeroPowerW.Should().BeGreaterThan(Reference().AeroPowerW);
    }

    [Theory]
    [InlineData(0, 15, 1.0, 0.25)]
    [InlineData(1, 0, 1.0, 0.25)]
    [InlineData(1, 15, 0, 0.25)]
    [InlineData(1, 15, 1.0, 0)]
    public void Non_positive_inputs_are_rejected(double mass, double speed, double span, double area)
    {
        var act = () => AeroModel.Cruise(mass, speed, span, area, 0.05, 0.8);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }
}
