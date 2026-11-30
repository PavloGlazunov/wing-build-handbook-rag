using FluentAssertions;

namespace FpvBuildAdvisor.Tests;

public class SmokeTests
{
    [Fact]
    public void Solution_builds() => true.Should().BeTrue();
}
