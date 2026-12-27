# ADR-0017: Tests stub Claude through delegates; integration tests are opt-in

**Date**: 2026-11-25
**Recorded**: 2026-12-25 (retrospective)
**Status**: accepted
**Deciders**: Project owner, with Claude

## Context

The code calls Claude, Vertex, Qdrant, Ollama and a reranker. A test run that needs credentials or running containers would not be run, and CI has no paid keys and no PDFs (vendor PDFs are not in git, ADR-0007).
The project plan set a rule from the start: no interface without two implementations, and a fake in a test counts as one.
PdfPig is managed, but PDFtoImage ships a native PDFium per platform.

## Decision

Unit tests call nothing external. Claude reaches the code as delegates, for example the `send` function of `ClaudeConversation` and the completer functions behind `SpecExtractor`, `PinoutExtractor` and `DiagramDescriber`, so tests build a `BetaMessage` from JSON and pass it in. Other services are stubbed with `FakeDocStore`, `FakeEmbeddingGenerator` and `FakeHttpHandler`. Tests that need a real service use `SkippableFact` and run only when an environment variable is set: `FPV_QDRANT_TEST`, `FPV_VERTEX_TEST` (plus `FPV_GCP_PROJECT`), `FPV_OLLAMA_TEST`, `FPV_OLLAMA_CHAT_TEST`, `FPV_RERANK_TEST`. CI runs `dotnet test` in Release on `windows-latest` and never calls a model; the end-to-end eval does not run in CI.

## Alternatives Considered

### Alternative 1: Run the end-to-end eval in CI
- **Pros**: catches answer regressions automatically.
- **Cons**: needs paid Claude calls, a running Qdrant and the vendor PDFs, none of which CI has.
- **Why not**: the owner decided against it. Replay of recorded cassettes (ADR-0033) covers the plumbing without a model.

### Alternative 2: Interfaces for every external call
- **Pros**: familiar mocking style.
- **Cons**: an interface with one production implementation adds a layer for nothing.
- **Why not**: delegates and a few real ports (`IDocStore`, `IEmbeddingGenerator`, `IReranker`, `IModelConversation`) are enough (ADR-0021).

## Consequences

### Positive
- `dotnet test` works on a clean machine with no secrets.
- Unit tests must not need Application Default Credentials: for example `ClaudeClientFactory.CreateFallbackHandler` was split out because building a Vertex client reads ADC.
- Repo-data tests (`RepoCatalogTests`, `RepoWiringTests`) validate every real catalog file and a real board plan on each run.

### Negative
- Opt-in tests rot unless someone runs them; nothing in CI exercises Qdrant or the cloud paths.
- Tests use FluentAssertions 8.x (8.11.0). Its licence terms were flagged during planning and a downgrade to 7.x was offered but not taken.

### Risks
- A feature that only works against a real service (for example strict tools on Bedrock or Foundry) is untested; ADR-0019 lists what is unverified.

**Revisit if**: a hosted deployment needs CI to cover Qdrant, or the FluentAssertions licence becomes a problem.

## Related

- Commits: efe6479 (CI), b11519b, b118bcf (delegate-based agent), 14c3f07 (Qdrant store, whose integration tests are opt-in), 9d54a2c (real board wiring test)
- Code: `tests/WingBuildHandbook.Tests/Fakes/`, `.github/workflows/ci.yml`, `src/WingBuildHandbook.Infrastructure/Claude/ClaudeConversation.cs`, `ClaudeCompleters.cs`
- Docs: [0007-hand-collected-corpus-pdfs-not-in-git.md](0007-hand-collected-corpus-pdfs-not-in-git.md), [0021-core-holds-no-cloud-sdk.md](0021-core-holds-no-cloud-sdk.md), [0033-testing-agent-without-claude-replay-and-local-model.md](0033-testing-agent-without-claude-replay-and-local-model.md)
