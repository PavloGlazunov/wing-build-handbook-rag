using FluentAssertions;
using WingBuildHandbook.Core.Eval;

namespace WingBuildHandbook.Tests.Eval;

public class EvalCaseFilterTests
{
    private static readonly IReadOnlyList<EvalCase> Cases =
    [
        new("pinout-gps", "q1", ["TX5"]),
        new("compat-rx", "q2", ["CRSF"]),
        new("wiring-full", "q3", ["Rx5"]),
    ];

    [Fact]
    public void Filter_NamedIds_KeepsOnlyThoseCasesInFileOrder()
    {
        // Arrange
        string[] ids = ["wiring-full", "pinout-gps"];

        // Act
        var result = EvalCase.Filter(Cases, ids);

        // Assert
        result.Select(c => c.Id).Should().Equal("pinout-gps", "wiring-full");
    }

    [Fact]
    public void Filter_IdInDifferentCase_MatchesIgnoringCase()
    {
        // Arrange
        string[] ids = ["COMPAT-RX"];

        // Act
        var result = EvalCase.Filter(Cases, ids);

        // Assert
        result.Should().ContainSingle().Which.Id.Should().Be("compat-rx");
    }

    [Fact]
    public void Filter_NoIds_ReturnsEveryCase()
    {
        // Arrange
        string[] ids = [];

        // Act
        var result = EvalCase.Filter(Cases, ids);

        // Assert
        result.Should().HaveCount(3);
    }

    [Fact]
    public void Filter_UnknownId_ThrowsArgumentExceptionListingValidIds()
    {
        // Arrange
        string[] ids = ["nope"];

        // Act
        var act = () => EvalCase.Filter(Cases, ids);

        // Assert
        act.Should().Throw<ArgumentException>().WithMessage("*nope*").WithMessage("*pinout-gps*");
    }
}
