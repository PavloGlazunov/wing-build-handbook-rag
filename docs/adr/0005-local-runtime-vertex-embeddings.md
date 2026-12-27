# ADR-0005: Run everything locally; embeddings from Vertex AI `gemini-embedding-001`

**Date**: 2026-11-25
**Recorded**: 2026-12-25 (retrospective)
**Status**: accepted
**Deciders**: Project owner, with Claude

## Context

Anthropic offers no embeddings API, so a separate embedding source is needed. Questions are in Ukrainian over a mostly English corpus,
so the model must be multilingual. The owner wanted to try GCP for the experience and for the portfolio. Deployment was not a goal
of the first version.

## Decision

The app, Qdrant and the CLI run on the developer machine. Only embeddings leave it, through the managed Vertex AI embeddings REST API
(`gemini-embedding-001`, 768 dimensions) with Application Default Credentials. Chunks are embedded as `RETRIEVAL_DOCUMENT` and queries
as `RETRIEVAL_QUERY`. Deployment is a separate, later phase.

## Alternatives Considered

### Alternative 1: Voyage AI
- **Pros**: the assistant's first recommendation as a dedicated embeddings provider.
- **Why not**: the owner preferred to learn GCP.

### Alternative 2: Local ONNX model (bge-small, MiniLM)
- **Pros**: free and offline.
- **Why not**: not chosen at the time; a local multilingual model (bge-m3 through Ollama) was added later as an option (ADR-0028).

### Alternative 3: OpenAI `text-embedding-3-small`
- **Why not**: no reason to add a third vendor.

### Alternative 4: Own embedding service on Cloud Run (TEI or ONNX)
- **Cons**: more DevOps and a slower start.
- **Why not**: the managed API gives the same result with less to run.

### Alternative 5: Containers and Cloud Run from day one
- **Why not**: deployment was left as a separate phase; the app stays local, GCP only for embeddings.

## Consequences

### Positive
- No embedding server to run; the multilingual model handles Ukrainian queries.
- Credentials come from ADC, no key to store.

### Negative
- Ingest and search need network access and a GCP project; free-tier quotas can return 429 (the generator retries).

### Risks
- A model change needs a re-embed; the collection and its vector size follow the provider (ADR-0028).

**Revisit if**: the app is deployed to the cloud, or a measured comparison on the Ukrainian questions favours another model.

## Related

- Commits: 47c5a0d (Vertex embedding generator)
- Code: `src/WingBuildHandbook.Embeddings.Vertex/VertexEmbeddingGenerator.cs`, `src/WingBuildHandbook.Cli/appsettings.json` (`Gcp` section)
- Docs: [0019-claude-on-vertex-one-client-factory.md](0019-claude-on-vertex-one-client-factory.md), [0028-embedding-providers-as-adapter-projects.md](0028-embedding-providers-as-adapter-projects.md), [0006-qdrant-in-podman-deterministic-ids.md](0006-qdrant-in-podman-deterministic-ids.md)
