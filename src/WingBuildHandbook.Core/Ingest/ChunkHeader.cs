using System.Text;
using WingBuildHandbook.Core.VectorStore;

namespace WingBuildHandbook.Core.Ingest;

/// <summary>
/// Contextual chunk header: a few deterministic lines (component, heading path) put in front of the chunk
/// text for embedding only. A bare "TX2 RX2 4V5" paragraph then still says which board and section it belongs to.
/// The stored and cited text stays the raw chunk.
/// </summary>
public static class ChunkHeader
{
    public static string EmbedText(DocChunk chunk)
    {
        var header = new StringBuilder();
        if (chunk.ComponentId is { Length: > 0 } component) header.Append("Component: ").Append(component).Append('\n');
        if (!string.IsNullOrWhiteSpace(chunk.Heading)) header.Append("Section: ").Append(chunk.Heading).Append('\n');
        return header.Length == 0 ? chunk.Text : header.Append('\n').Append(chunk.Text).ToString();
    }
}
