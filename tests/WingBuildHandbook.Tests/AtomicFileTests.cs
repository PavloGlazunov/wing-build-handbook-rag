using FluentAssertions;
using WingBuildHandbook.Core;

namespace WingBuildHandbook.Tests;

public class AtomicFileTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("fpv-atomic").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public async Task WriteAllTextAsync_NewFile_WritesTextAndLeavesNoTempFile()
    {
        // Arrange
        var path = Path.Combine(_dir, "a.json");

        // Act
        await AtomicFile.WriteAllTextAsync(path, "{}");

        // Assert
        File.ReadAllText(path).Should().Be("{}");
        Directory.GetFiles(_dir).Should().Equal(path);
    }

    [Fact]
    public async Task WriteAllTextAsync_ExistingFile_ReplacesContent()
    {
        // Arrange
        var path = Path.Combine(_dir, "a.json");
        File.WriteAllText(path, "old");

        // Act
        await AtomicFile.WriteAllTextAsync(path, "new");

        // Assert
        File.ReadAllText(path).Should().Be("new");
    }

    [Fact]
    public async Task WriteAllTextAsync_CancelledToken_KeepsOldContentAndLeavesNoTempFile()
    {
        // Arrange
        var path = Path.Combine(_dir, "a.json");
        File.WriteAllText(path, "old");
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        // Act
        var act = () => AtomicFile.WriteAllTextAsync(path, "new", cts.Token);

        // Assert
        await act.Should().ThrowAsync<OperationCanceledException>();
        File.ReadAllText(path).Should().Be("old");
        Directory.GetFiles(_dir).Should().Equal(path);
    }

    [Fact]
    public void WriteAllText_ExistingFile_ReplacesContent()
    {
        // Arrange
        var path = Path.Combine(_dir, "a.md");
        File.WriteAllText(path, "old");

        // Act
        AtomicFile.WriteAllText(path, "new");

        // Assert
        File.ReadAllText(path).Should().Be("new");
        Directory.GetFiles(_dir).Should().Equal(path);
    }
}
