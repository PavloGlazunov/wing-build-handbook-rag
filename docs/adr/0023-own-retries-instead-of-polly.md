# ADR-0023: Own retries instead of Polly; transient failures are marked unavailable

**Date**: 2026-11-30
**Recorded**: 2026-12-25 (retrospective)
**Status**: accepted
**Deciders**: Project owner, with Claude

## Context

Vertex embeddings answer 429 and 5xx under load, and Qdrant can be briefly unavailable while a container starts.
Without retries an ingest or an eval run dies on the first blip. Without a clear signal the model answers from memory when search is down, which is the worst outcome for a grounded assistant.
Retry code was needed in only two places, both small.

## Decision

Retries are hand-written where they are needed, with no resilience library. The Vertex embedding generator makes up to three attempts with exponential backoff and obeys `Retry-After`, never waiting more than 30 seconds. `QdrantRetry` makes up to three attempts, starting at 500 ms and doubling, on `Unavailable`, `DeadlineExceeded` and `ResourceExhausted`, and only for calls that are safe to repeat. The Ollama embedding generator does not retry: the server is local, so a failure means it is down. The Anthropic SDK's own retry behaviour is left as it is.

A failed tool returns `{"error": ...}`. When the failure is transient (an `HttpRequestException` with no status, 429 or 5xx, or an `IOException`), the result also carries `"unavailable": true`, and the system prompt tells the model to say the search is down rather than answer from memory. `QdrantDocStore` wraps gRPC errors in `IOException` so Core needs no gRPC types.

## Alternatives Considered

### Alternative 1: Polly
- **Pros**: a standard resilience library with policies for retry, timeout and circuit breaking.
- **Cons**: a new dependency and configuration for two retry loops that already work.
- **Why not**: a package and its configuration would outweigh two small loops that already work. No Polly package is in the solution.

## Consequences

### Positive
- The loops are short and covered by tests (`RetryDelay` and `QdrantRetry` take their delay as a parameter).
- The `unavailable` flag keeps the assistant from inventing an answer when retrieval is down.

### Negative
- No circuit breaker or shared policy: each call site decides for itself.
- Vertex 400, 401 and 403 are ordinary errors, not "unavailable": retrying a bad credential or request cannot help, so the model sees the error message.

### Risks
- A new external service needs its own retry decision; nothing forces one. A service added without it fails on its first blip.

**Revisit if**: more services need retries, or a circuit breaker is wanted for a hosted deployment.

## Related

- Commits: dec68cb (unavailable services), cc212e7 (Qdrant retry, Vertex `Retry-After`)
- Code: `src/WingBuildHandbook.Infrastructure/VectorStore/QdrantRetry.cs`, `src/WingBuildHandbook.Embeddings.Vertex/VertexEmbeddingGenerator.cs`, `src/WingBuildHandbook.Core/Agent/AdvisorTools.cs` (`IsUnavailable`), `src/WingBuildHandbook.Core/Agent/SystemPrompt.cs`
- Docs: `ARCHITECTURE.md` ("Answering a question"), [0011-grounding-check-warns-not-blocks.md](0011-grounding-check-warns-not-blocks.md), [0021-core-holds-no-cloud-sdk.md](0021-core-holds-no-cloud-sdk.md)
