using FluentAssertions;
using FpvBuildAdvisor.Core.Ingest;

namespace FpvBuildAdvisor.Tests.Ingest;

public class DiagramDescriberTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("fpv-vision").FullName;
    private readonly string _pdf;

    public DiagramDescriberTests()
    {
        _pdf = Path.Combine(_dir, "sheet.pdf");
        File.WriteAllBytes(_pdf, DocumentLoaderTests.BuildPdf("Alpha", "Beta"));
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public async Task Returns_cached_description_without_calling_describe()
    {
        var cacheDir = Path.Combine(_dir, "cache");
        Directory.CreateDirectory(cacheDir);
        File.WriteAllText(Path.Combine(cacheDir, DiagramDescriber.CacheKey(_pdf, 1) + ".md"), "cached pinout");
        var calls = 0;
        var describer = new DiagramDescriber(cacheDir, (_, _) => { calls++; return Task.FromResult("fresh"); });

        var text = await describer.DescribeAsync(_pdf, 1, CancellationToken.None);

        text.Should().Be("cached pinout");
        calls.Should().Be(0);
    }

    [Fact]
    public async Task Caches_new_description()
    {
        var cacheDir = Path.Combine(_dir, "cache2");
        var calls = 0;
        var describer = new DiagramDescriber(cacheDir, (png, _) =>
        {
            calls++;
            png.Should().NotBeEmpty();
            return Task.FromResult("described");
        });

        var first = await describer.DescribeAsync(_pdf, 2, CancellationToken.None);
        var second = await describer.DescribeAsync(_pdf, 2, CancellationToken.None);

        first.Should().Be("described");
        second.Should().Be("described");
        calls.Should().Be(1);
        File.Exists(Path.Combine(cacheDir, DiagramDescriber.CacheKey(_pdf, 2) + ".md")).Should().BeTrue();
    }

    [Fact]
    public void Cache_key_depends_on_path_page_and_file_length()
    {
        var k1 = DiagramDescriber.CacheKey(_pdf, 1);
        var k2 = DiagramDescriber.CacheKey(_pdf, 2);
        k1.Should().NotBe(k2);
        k1.Should().HaveLength(64); // sha256 hex
        File.AppendAllText(_pdf, "x");
        DiagramDescriber.CacheKey(_pdf, 1).Should().NotBe(k1);
    }

    [Fact]
    public void Min_text_threshold_is_50() => DiagramDescriber.MinTextChars.Should().Be(50);
}
