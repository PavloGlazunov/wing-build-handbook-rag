using FluentAssertions;

namespace WingBuildHandbook.Tests;

public class SmokeTests
{
    [Fact]
    public void Solution_builds() => true.Should().BeTrue();
}
