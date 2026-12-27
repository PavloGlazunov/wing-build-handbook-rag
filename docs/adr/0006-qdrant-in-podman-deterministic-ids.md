# ADR-0006: Qdrant in Podman, with deterministic chunk ids and idempotent ingest

**Date**: 2026-11-25
**Recorded**: 2026-12-25 (retrospective)
**Status**: accepted
**Deciders**: Project owner, with Claude

## Context

The assistant needs a vector store with metadata filters: a question often targets one component or one kind of document. The corpus
is small (around 200 chunks at the start), so a store this capable is more than the data needs, but the project is meant to show a
complete RAG stack. Ingest is run repeatedly while the chunker and embedder change, so it must be safe to repeat.

## Decision

Qdrant runs in a local Podman container (`podman/qdrant.ps1`, gRPC on port 6334). Each chunk is stored with `docType` and `componentId`
payload fields for filtering. A chunk's point id is a name-based UUID (v5) of `componentId/source#chunkIndex`, so re-ingest overwrites
rather than duplicates. Before a document's new chunks are written, its old chunks are deleted, because a changed chunk count would
otherwise leave stale ones.

## Alternatives Considered

### Alternative 1: SQLite with sqlite-vec
- **Pros**: zero infrastructure; it was the assistant's recommended option.
- **Cons**: less like a production RAG setup, fewer filtering and hybrid-search features.
- **Why not**: the owner picked Qdrant, run locally in Podman.

### Alternative 2: SQL Server with vectors as `varbinary` and cosine similarity in code
- **Why not**: not a standard way to do RAG; the similarity search would be hand-written.

### Alternative 3: Id from `source#chunkIndex` (the first plan)
- **Why not**: two datasheets can both be called `manual.pdf`, so the component id was added to the key.

## Consequences

### Positive
- Idempotent re-ingest; payload filters; later hybrid (dense and sparse) search in the same store.
- A document's stored content hash lets ingest skip unchanged documents.

### Negative
- A container to run for ingest, search and chat.
- The collection name and vector size depend on the embedding provider (one collection per provider, ADR-0028); the first collection was replaced by `fpv_docs_v2` with named dense and sparse vectors.

### Risks
- A change of id scheme orphans old points; the id is fixed by a test-covered helper.

**Revisit if**: the corpus or the user count grows enough to need a hosted or clustered store.

## Related

- Commits: 14c3f07 (Qdrant document store), 8676ef0 (drop a document's old chunks before upserting), 87fb9a9 (hybrid search with named vectors)
- Code: `src/WingBuildHandbook.Core/VectorStore/DeterministicGuid.cs`, `DocChunk.cs` (`PointId`); `src/WingBuildHandbook.Infrastructure/VectorStore/QdrantDocStore.cs`; `podman/qdrant.ps1`
- Docs: [0028-embedding-providers-as-adapter-projects.md](0028-embedding-providers-as-adapter-projects.md), [0018-dense-retrieval-default-experiments-opt-in.md](0018-dense-retrieval-default-experiments-opt-in.md), [0024-content-keyed-disk-caches.md](0024-content-keyed-disk-caches.md)
