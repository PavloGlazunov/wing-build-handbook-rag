# ADR-0024: Disk caches are keyed by content and store only validated results

**Date**: 2026-11-30 (extended 2026-12-18 to 2026-12-22)
**Recorded**: 2026-12-25 (retrospective)
**Status**: accepted
**Deciders**: Project owner, with Claude

## Context

Several steps cost money or minutes and repeat on every run: vision transcription of image-only datasheet pages (Claude), query embeddings, cross-encoder scores (about a minute per query on CPU) and structured extraction of specs and pinouts (Claude).
The first vision cache was keyed by file path and size. Moving the repository meant paying again, and an edit that kept the size returned stale text.
`ingest` and `extract-pinouts` run as separate short-lived CLI processes, so a cache must outlive the process.

## Decision

Every cache lives under `data/.cache/` (git-ignored) and is keyed by a hash of what the result was computed from, never by a path:

| Cache | Key |
|---|---|
| Vision transcriptions (`DiagramDescriber`) | file content hash and page |
| Query embeddings (`QueryEmbeddingCache`) | provider, model, dimensions and text; documents pass through |
| Rerank scores (`CachedReranker`) | what the server runs (model, input length), query and passage |
| Extraction completions (`ExtractionCache`) | model, system prompt, schema and document text (pinouts add component id and name) |

Ingest also skips a document whose content hash (including chunk header and `SparseEncoder.Version`) matches the one stored in Qdrant. An entry is written only after the result is usable: an extraction is stored after it parsed, an empty answer is never stored, and files are written through a temp file and a move (`AtomicFile`). For extraction only the raw completion is stored; parsing, the stated-numbers check and id assignment run again on every read, so a code fix applies to old entries. `extract-pinouts --force` passes `refresh`: it skips the stored answer and replaces the entry only if the new answer parses.

## Alternatives Considered

### Alternative 1: `IMemoryCache` for extraction
- **Pros**: no file code.
- **Cons**: the CLI processes are short-lived.
- **Why not**: the cache must survive between `ingest` and `extract-pinouts` runs.

### Alternative 2: `HybridCache`
- **Pros**: a standard abstraction with stampede protection.
- **Cons**: there is no file-based L2, so the same file code would sit under another layer; Core would also take a `Microsoft.Extensions.Caching.*` dependency.
- **Why not**: the whole cache is about 70 lines with no package.

### Alternative 3: Redis
- **Pros**: shared, with TTL and eviction.
- **Cons**: another service to run.
- **Why not**: one user on one machine, and the app is not containerised.

### Alternative 4: Cache chat answers
- **Pros**: repeated questions would cost nothing.
- **Cons**: questions rarely repeat word for word, and context and catalog change between runs.
- **Why not**: prompt caching already covers the expensive part (ADR-0012).

## Consequences

### Positive
- Moving or renaming the repository costs nothing, and re-runs of the retrieval eval are cheap.
- A parse failure or a bad answer is never replayed, and a fixed parser improves old entries.

### Negative
- No eviction or TTL; the folder only grows. No hit or miss metrics.

### Risks
- A parsed but wrong extraction would be replayed forever. `refresh` on `--force` is the way out. If the prompt, schema or model changes, the key changes, so old entries are simply not read.

**Revisit if**: a hosted web app runs several replicas. The first step would be a shared volume; Redis only if TTL or eviction is needed, behind a new port.

## Related

- Commits: dec68cb (content-keyed vision cache, stored document hash), cc212e7 (query embedding cache), a22fb02 (rerank cache), 5647eec (extraction cache), 04c6783 (pinout cache), d46e2b2 (`AtomicFile`), 6d2436e (drive-letter fix of the old path-based key)
- Code: `src/WingBuildHandbook.Core/Extraction/ExtractionCache.cs`, `src/WingBuildHandbook.Core/Embeddings/QueryEmbeddingCache.cs`, `src/WingBuildHandbook.Core/Rerank/CachedReranker.cs`, `src/WingBuildHandbook.Core/Ingest/DiagramDescriber.cs`, `src/WingBuildHandbook.Core/AtomicFile.cs`
- Docs: `ARCHITECTURE.md` ("Caches"), [0009-vision-transcription-for-diagrams.md](0009-vision-transcription-for-diagrams.md), [0012-prompt-cache-layout-and-pricing.md](0012-prompt-cache-layout-and-pricing.md), [0027-attached-pdf-is-untrusted.md](0027-attached-pdf-is-untrusted.md)
