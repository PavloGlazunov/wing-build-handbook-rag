# ADR-0028: Embedding providers as adapter projects, one collection each

**Date**: 2026-12-02
**Recorded**: 2026-12-25 (retrospective)
**Status**: accepted
**Deciders**: Project owner, with Claude

## Context

Embeddings came from Vertex AI only ([ADR-0005](0005-local-runtime-vertex-embeddings.md)). The owner wanted a local option
(Ollama with a multilingual model) for offline work, no rate limits and a measured comparison. The goal was not cost. The
questions are Ukrainian and the corpus is mostly English, so the model must be multilingual. A vector from one model cannot
be searched with a vector from another, and the dimensions differ (768 and 1024).

## Decision

Each provider is its own project that references only Core: `Embeddings.Vertex` (Google.Apis.Auth lives only here) and
`Embeddings.Ollama` (local `bge-m3`, 1024 dims, plain `HttpClient`). Adapters hold no DI code. `Embeddings:Provider` picks the
provider in one place, `AddWingBuildHandbook`, which also sets the Qdrant vector size and collection from the active
provider (`fpv_docs_v2` for Vertex, `fpv_docs_bge_m3` for Ollama), so switching back and forth needs no re-ingest. Vertex stays the default.

## Alternatives Considered

### Alternative 1: Ollama adapter inside Infrastructure
- **Pros**: fewer projects.
- **Cons**: the embedding SDKs stay next to Qdrant and Claude code.
- **Why not**: the owner asked for providers as separate projects, in the way of ports and adapters; the same shape was reused later for `Rerank.Tei` and `Chat.Ollama`.

### Alternative 2: Provider, collection and vector size as three config keys
- **Pros**: no derived configuration.
- **Cons**: easy to set one and forget the other two.
- **Why not**: a mismatch would show up late as a Qdrant error or, worse, mixed vectors.

### Alternative 3: Other local models and in-process ONNX
- **Pros**: smaller or simpler.
- **Cons**: `nomic-embed-text` is weak on Ukrainian; `qwen3-embedding:4b` has 2560 dims and needs a query instruction prefix; multilingual-e5 needs `query:` and `passage:` prefixes; ONNX in process means more code.
- **Why not**: `bge-m3` is multilingual, 1024 dims and needs no prefix. A client library such as OllamaSharp was also left out, for the same reason as ONNX: more dependencies for a simple HTTP call.

## Consequences

### Positive
- Core and the hosts never see a provider type; a new provider is a new project, an `EmbeddingOptions` name and a case in `AddWingBuildHandbook`.
- Retrieval experiments run on Ollama for $0 ([ADR-0030](0030-roadmap-ordered-by-cost-to-test.md)).

### Negative
- Two collections to keep in step with the corpus.

### Risks
- A changed model or dimension needs `--force-embed`; `Dimensions` is checked on every Ollama response.

**Revisit if**: the eval numbers show the local model is worse on the Ukrainian part ([ADR-0031](0031-labelled-retrieval-set-first.md)), or a provider needs more than an options class and a generator.

## Related

- Commits: c7f9524 (local bge-m3 embeddings)
- Code: `src/WingBuildHandbook.Embeddings.Vertex/`, `src/WingBuildHandbook.Embeddings.Ollama/`, `src/WingBuildHandbook.Infrastructure/ServiceCollectionExtensions.cs`, `src/WingBuildHandbook.Infrastructure/Embeddings/EmbeddingOptions.cs`
- Docs: ARCHITECTURE.md "Adapters in detail"; [ADR-0021](0021-core-holds-no-cloud-sdk.md)
