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
    public void LegacyCacheKey_DriveLetterCaseDiffers_IgnoresCase()
    {
        // Arrange
        // Shells report the same file as "c:\repo" or "C:\repo"; the old cache must not miss (and re-bill) because of that.
        Skip.IfNot(OperatingSystem.IsWindows(), "drive letters exist on Windows only");
        var full = Path.GetFullPath(_pdf);
        var lower = char.ToLowerInvariant(full[0]) + full[1..];
        var upper = char.ToUpperInvariant(full[0]) + full[1..];

        // Act
        var lowerKey = DiagramDescriber.LegacyCacheKey(lower, 1);
        var upperKey = DiagramDescriber.LegacyCacheKey(upper, 1);

        // Assert
        lowerKey.Should().Be(upperKey);
    }

    [Fact]
    public void CacheKey_CopiesOfFileInDifferentFolders_ReturnSameKey()
    {
        // Arrange
        var moved = Path.Combine(Directory.CreateDirectory(Path.Combine(_dir, "moved-repo")).FullName, "sheet.pdf");
        File.Copy(_pdf, moved);

        // Act
        var movedKey = DiagramDescriber.CacheKey(moved, 1);
        var originalKey = DiagramDescriber.CacheKey(_pdf, 1);

        // Assert
        movedKey.Should().Be(originalKey);
    }

    [Fact]
    public async Task DescribeAsync_DescriptionCachedUnderLegacyKey_ReusesItAndMovesToNewKey()
    {
        // Arrange
        var cacheDir = Path.Combine(_dir, "legacy-cache");
        Directory.CreateDirectory(cacheDir);
        File.WriteAllText(Path.Combine(cacheDir, DiagramDescriber.LegacyCacheKey(_pdf, 1) + ".md"), "old cached pinout");
        var calls = 0;
        var describer = new DiagramDescriber(cacheDir, (_, _) => { calls++; return Task.FromResult("fresh"); });

        // Act
        var text = await describer.DescribeAsync(_pdf, 1, CancellationToken.None);

        // Assert
        text.Should().Be("old cached pinout");
        calls.Should().Be(0);
        File.ReadAllText(Path.Combine(cacheDir, DiagramDescriber.CacheKey(_pdf, 1) + ".md")).Should().Be("old cached pinout");
    }

    [Fact]
    public async Task TryGetCached_LegacyDescriptionOlderThanPdf_IsNotMigrated()
    {
        // Arrange
        var cacheDir = Path.Combine(_dir, "stale-legacy");
        Directory.CreateDirectory(cacheDir);
        var legacy = Path.Combine(cacheDir, DiagramDescriber.LegacyCacheKey(_pdf, 1) + ".md");
        File.WriteAllText(legacy, "transcription of the previous revision");
        File.SetLastWriteTimeUtc(legacy, File.GetLastWriteTimeUtc(_pdf).AddMinutes(-5));
        var describer = new DiagramDescriber(cacheDir, (_, _) => Task.FromResult("fresh"));

        // Act
        var cached = describer.TryGetCached(_pdf, 1);

        // Assert
        cached.Should().BeNull();
        File.Exists(Path.Combine(cacheDir, DiagramDescriber.CacheKey(_pdf, 1) + ".md")).Should().BeFalse();
    }

    [Fact]
    public async Task DescribeAsync_EmptyDescription_IsReturnedButNotCached()
    {
        // Arrange
        var cacheDir = Path.Combine(_dir, "empty-cache");
        var calls = 0;
        var describer = new DiagramDescriber(cacheDir, (_, _) => { calls++; return Task.FromResult(calls == 1 ? "  " : "real"); });

        // Act
        var first = await describer.DescribeAsync(_pdf, 1, CancellationToken.None);
        var cachedAfterFirst = describer.TryGetCached(_pdf, 1);
        var second = await describer.DescribeAsync(_pdf, 1, CancellationToken.None);

        // Assert
        first.Should().Be("  ");
        cachedAfterFirst.Should().BeNull();
        second.Should().Be("real");
        calls.Should().Be(2);
    }

    [Fact]
    public async Task DescribeAsync_BlankCacheFile_IsTreatedAsMissAndRewritten()
    {
        // Arrange
        var cacheDir = Path.Combine(_dir, "blank-cache");
        Directory.CreateDirectory(cacheDir);
        var file = Path.Combine(cacheDir, DiagramDescriber.CacheKey(_pdf, 1) + ".md");
        File.WriteAllText(file, "");
        var describer = new DiagramDescriber(cacheDir, (_, _) => Task.FromResult("fresh"));

        // Act
        var text = await describer.DescribeAsync(_pdf, 1, CancellationToken.None);

        // Assert
        text.Should().Be("fresh");
        File.ReadAllText(file).Should().Be("fresh");
        Directory.GetFiles(cacheDir, "*.tmp").Should().BeEmpty();
    }

    [Fact]
    public async Task DescribeAsync_CachedDescription_ReturnsItWithoutCallingDescribe()
    {
        // Arrange
        var cacheDir = Path.Combine(_dir, "cache");
        Directory.CreateDirectory(cacheDir);
        File.WriteAllText(Path.Combine(cacheDir, DiagramDescriber.CacheKey(_pdf, 1) + ".md"), "cached pinout");
        var calls = 0;
        var describer = new DiagramDescriber(cacheDir, (_, _) => { calls++; return Task.FromResult("fresh"); });

        // Act
        var text = await describer.DescribeAsync(_pdf, 1, CancellationToken.None);

        // Assert
        text.Should().Be("cached pinout");
        calls.Should().Be(0);
    }

    [Fact]
    public async Task DescribeAsync_NewDescription_IsCachedAndReused()
    {
        // Arrange
        var cacheDir = Path.Combine(_dir, "cache2");
        var calls = 0;
        var describer = new DiagramDescriber(cacheDir, (png, _) =>
        {
            calls++;
            png.Should().NotBeEmpty();
            return Task.FromResult("described");
        });

        // Act
        var first = await describer.DescribeAsync(_pdf, 2, CancellationToken.None);
        var second = await describer.DescribeAsync(_pdf, 2, CancellationToken.None);

        // Assert
        first.Should().Be("described");
        second.Should().Be("described");
        calls.Should().Be(1);
        File.Exists(Path.Combine(cacheDir, DiagramDescriber.CacheKey(_pdf, 2) + ".md")).Should().BeTrue();
    }

    [Fact]
    public void CacheKey_PageOrFileContentChanges_ReturnsDifferentKey()
    {
        // Arrange
        var k1 = DiagramDescriber.CacheKey(_pdf, 1);

        // Act
        var k2 = DiagramDescriber.CacheKey(_pdf, 2);
        File.AppendAllText(_pdf, "x");
        var k1AfterEdit = DiagramDescriber.CacheKey(_pdf, 1);

        // Assert
        k1.Should().NotBe(k2);
        k1.Should().HaveLength(64); // sha256 hex
        k1AfterEdit.Should().NotBe(k1);
    }

    [Fact]
    public void MinTextChars_Constant_IsFifty()
    {
        // Arrange
        const int expected = 50;

        // Act
        var threshold = DiagramDescriber.MinTextChars;

        // Assert
        threshold.Should().Be(expected);
    }

    [Fact]
    public void TryGetCached_DescribedAndNeverDescribedPages_ReturnsCachedTextOrNull()
    {
        // Arrange
        var cacheDir = Path.Combine(_dir, "cache");
        Directory.CreateDirectory(cacheDir);
        File.WriteAllText(Path.Combine(cacheDir, DiagramDescriber.CacheKey(_pdf, 1) + ".md"), "cached pinout");
        var describer = new DiagramDescriber(cacheDir, (_, _) => throw new InvalidOperationException("vision must not be called"));

        // Act
        var described = describer.TryGetCached(_pdf, 1);
        var neverDescribed = describer.TryGetCached(_pdf, 2);

        // Assert
        described.Should().Be("cached pinout");
        neverDescribed.Should().BeNull();
    }

    [Fact]
    public void TryGetCached_MissingCacheFolder_DoesNotCreateFolder()
    {
        // Arrange
        var cacheDir = Path.Combine(_dir, "never-created");
        var describer = new DiagramDescriber(cacheDir, (_, _) => Task.FromResult(""));

        // Act
        describer.TryGetCached(_pdf, 1);

        // Assert
        Directory.Exists(cacheDir).Should().BeFalse();
    }
}
