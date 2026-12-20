namespace WingBuildHandbook.Core.Ingest;

/// <summary>Text of one source page. <see cref="Page"/> is 1-based for PDFs and null for single-body files (markdown).</summary>
public sealed record PageText(int? Page, string Text);

/// <summary>
/// A chunk ready for embedding. <see cref="Index"/> is global across all pages of one document.
/// <see cref="Heading"/> is the markdown heading path the chunk sits under on its page ("A &gt; B"), null when it has none.
/// <see cref="Parent"/> is the text of the larger chunk this small one was cut from (small-to-big), null when it stands alone.
/// </summary>
public sealed record ChunkText(string Text, int? Page, int Index, string? Heading = null, string? Parent = null);
