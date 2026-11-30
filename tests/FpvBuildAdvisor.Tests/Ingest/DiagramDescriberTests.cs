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

    [SkippableFact]
    public void Cache_key_ignores_the_case_of_the_drive_letter()
    {
        // Shells report the same file as "c:\repo" or "C:\repo"; the cache must not miss (and re-bill) because of that.
        Skip.IfNot(OperatingSystem.IsWindows(), "drive letters exist on Windows only");
        var full = Path.GetFullPath(_pdf);
        var lower = char.ToLowerInvariant(full[0]) + full[1..];
        var upper = char.ToUpperInvariant(full[0]) + full[1..];

        DiagramDescriber.CacheKey(lower, 1).Should().Be(DiagramDescriber.CacheKey(upper, 1));
    }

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

    [Fact]
    public void TryGetCached_returns_the_cached_text_and_null_when_the_page_was_never_described()
    {
        var cacheDir = Path.Combine(_dir, "cache");
        Directory.CreateDirectory(cacheDir);
        File.WriteAllText(Path.Combine(cacheDir, DiagramDescriber.CacheKey(_pdf, 1) + ".md"), "cached pinout");
        var describer = new DiagramDescriber(cacheDir, (_, _) => throw new InvalidOperationException("vision must not be called"));

        describer.TryGetCached(_pdf, 1).Should().Be("cached pinout");
        describer.TryGetCached(_pdf, 2).Should().BeNull();
    }

    [Fact]
    public void TryGetCached_does_not_create_the_cache_folder()
    {
        var cacheDir = Path.Combine(_dir, "never-created");

        new DiagramDescriber(cacheDir, (_, _) => Task.FromResult("")).TryGetCached(_pdf, 1);

        Directory.Exists(cacheDir).Should().BeFalse();
    }
}
