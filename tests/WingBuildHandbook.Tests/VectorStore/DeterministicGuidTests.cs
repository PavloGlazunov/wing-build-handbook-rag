using FluentAssertions;
using WingBuildHandbook.Core.VectorStore;

namespace WingBuildHandbook.Tests.VectorStore;

public class DeterministicGuidTests
{
    [Fact]
    public void Same_input_same_guid() =>
        DeterministicGuid.FromString("a.pdf#3").Should().Be(DeterministicGuid.FromString("a.pdf#3"));

    [Fact]
    public void Different_input_different_guid() =>
        DeterministicGuid.FromString("a.pdf#3").Should().NotBe(DeterministicGuid.FromString("a.pdf#4"));

    [Fact]
    public void Version_nibble_is_5()
    {
        var text = DeterministicGuid.FromString("anything").ToString("D");
        text[14].Should().Be('5');          // xxxxxxxx-xxxx-5xxx-...
        "89ab".Should().Contain(text[19].ToString()); // RFC 4122 variant
    }
}
