namespace WingBuildHandbook.Core.Ingest;

public sealed record LoadedDocument(string Path, DocType DocType, string? ComponentId, IReadOnlyList<PageText> Pages);
