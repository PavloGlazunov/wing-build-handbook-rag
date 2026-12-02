using FluentAssertions;
using WingBuildHandbook.Core.Ingest;

namespace WingBuildHandbook.Tests.Ingest;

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
    public void Legacy_cache_key_ignores_the_case_of_the_drive_letter()
    {
        // Shells report the same file as "c:\repo" or "C:\repo"; the old cache must not miss (and re-bill) because of that.
        Skip.IfNot(OperatingSystem.IsWindows(), "drive letters exist on Windows only");
        var full = Path.GetFullPath(_pdf);
        var lower = char.ToLowerInvariant(full[0]) + full[1..];
        var upper = char.ToUpperInvariant(full[0]) + full[1..];

        DiagramDescriber.LegacyCacheKey(lower, 1).Should().Be(DiagramDescriber.LegacyCacheKey(upper, 1));
    }

    [Fact]
    public void Copies_of_a_file_in_different_folders_share_a_cache_key()
    {
        var moved = Path.Combine(Directory.CreateDirectory(Path.Combine(_dir, "moved-repo")).FullName, "sheet.pdf");
        File.Copy(_pdf, moved);

        DiagramDescriber.CacheKey(moved, 1).Should().Be(DiagramDescriber.CacheKey(_pdf, 1));
    }

    [Fact]
    public async Task Description_cached_under_the_legacy_key_is_reused_and_moved_to_the_new_key()
    {
        var cacheDir = Path.Combine(_dir, "legacy-cache");
        Directory.CreateDirectory(cacheDir);
        File.WriteAllText(Path.Combine(cacheDir, DiagramDescriber.LegacyCacheKey(_pdf, 1) + ".md"), "old cached pinout");
        var calls = 0;
        var describer = new DiagramDescriber(cacheDir, (_, _) => { calls++; return Task.FromResult("fresh"); });

        var text = await describer.DescribeAsync(_pdf, 1, CancellationToken.None);

        text.Should().Be("old cached pinout");
        calls.Should().Be(0);
        File.ReadAllText(Path.Combine(cacheDir, DiagramDescriber.CacheKey(_pdf, 1) + ".md")).Should().Be("old cached pinout");
    }

    [Fact]
    public async Task Legacy_description_older_than_the_pdf_is_not_migrated()
    {
        var cacheDir = Path.Combine(_dir, "stale-legacy");
        Directory.CreateDirectory(cacheDir);
        var legacy = Path.Combine(cacheDir, DiagramDescriber.LegacyCacheKey(_pdf, 1) + ".md");
        File.WriteAllText(legacy, "transcription of the previous revision");
        File.SetLastWriteTimeUtc(legacy, File.GetLastWriteTimeUtc(_pdf).AddMinutes(-5));
        var describer = new DiagramDescriber(cacheDir, (_, _) => Task.FromResult("fresh"));

        describer.TryGetCached(_pdf, 1).Should().BeNull();
        File.Exists(Path.Combine(cacheDir, DiagramDescriber.CacheKey(_pdf, 1) + ".md")).Should().BeFalse();
    }

    [Fact]
    public async Task Empty_description_is_returned_but_not_cached()
    {
        var cacheDir = Path.Combine(_dir, "empty-cache");
        var calls = 0;
        var describer = new DiagramDescriber(cacheDir, (_, _) => { calls++; return Task.FromResult(calls == 1 ? "  " : "real"); });

        (await describer.DescribeAsync(_pdf, 1, CancellationToken.None)).Should().Be("  ");
        describer.TryGetCached(_pdf, 1).Should().BeNull();
        (await describer.DescribeAsync(_pdf, 1, CancellationToken.None)).Should().Be("real");
        calls.Should().Be(2);
    }

    [Fact]
    public async Task Blank_cache_file_is_treated_as_a_miss_and_rewritten()
    {
        var cacheDir = Path.Combine(_dir, "blank-cache");
        Directory.CreateDirectory(cacheDir);
        var file = Path.Combine(cacheDir, DiagramDescriber.CacheKey(_pdf, 1) + ".md");
        File.WriteAllText(file, "");
        var describer = new DiagramDescriber(cacheDir, (_, _) => Task.FromResult("fresh"));

        (await describer.DescribeAsync(_pdf, 1, CancellationToken.None)).Should().Be("fresh");
        File.ReadAllText(file).Should().Be("fresh");
        Directory.GetFiles(cacheDir, "*.tmp").Should().BeEmpty();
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
    public void Cache_key_depends_on_page_and_file_content()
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
