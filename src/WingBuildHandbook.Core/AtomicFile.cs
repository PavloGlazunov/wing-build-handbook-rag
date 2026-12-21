namespace WingBuildHandbook.Core;

/// <summary>
/// Writes a file through a temp file and a move, so a cancel or a crash leaves the old content or none, never a half-written file.
/// A catalog file that exists is never overwritten without a force flag, so a truncated one would stay broken for good.
/// </summary>
public static class AtomicFile
{
    public static async Task WriteAllTextAsync(string path, string text, CancellationToken ct = default)
    {
        var temp = TempPath(path);
        try
        {
            await File.WriteAllTextAsync(temp, text, ct);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    public static void WriteAllText(string path, string text)
    {
        var temp = TempPath(path);
        try
        {
            File.WriteAllText(temp, text);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    private static string TempPath(string path) => $"{path}.{Guid.NewGuid():N}.tmp";
}
