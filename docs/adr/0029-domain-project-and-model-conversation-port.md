# ADR-0029: A Domain project, and agent policy in Core behind a turn-level IModelConversation

**Date**: 2026-12-03
**Recorded**: 2026-12-25 (retrospective)
**Status**: accepted
**Deciders**: Project owner, with Claude

## Context

On 2026-12-02 the owner asked whether Clean Architecture fits the project. The answer was that it already does in spirit:
references point inward and Core has no cloud SDK ([ADR-0021](0021-core-holds-no-cloud-sdk.md)). Two things were not clean. The pure rules
(catalog model, compatibility, wiring) shared an assembly with PdfPig, Markdig and file IO. `AdvisorAgent` and `ChatSession`
(grounding, retry, rollback) are application policy, yet they were typed on Anthropic SDK messages and lived in Infrastructure.
The owner first chose "assessment only", then the next day asked for the changes.

## Decision

A `Domain` project with no package references holds the catalog model, `Compatibility` and `Wiring`. Extractors and pipelines
sit in `Core/Extraction`. `AdvisorAgent` and `ChatSession` move to `Core/Agent`, on a new turn-level port,
`IModelConversation`: send a user message, get the answer text back. `cache_control`, thinking blocks, strict tools and
`stop_details` stay in `ClaudeConversation` in Infrastructure. References run hosts → Infrastructure → adapters → Core → Domain.

## Alternatives Considered

### Alternative 1: Full Clean Architecture (Domain, Application, Infrastructure, Presentation)
- **Pros**: a familiar shape.
- **Cons**: MediatR/CQRS for a tool dispatcher that is a `switch`; repositories with no database (the catalog is JSON); DDD aggregates for a domain that is calculations over immutable records; a Result type when tools already return `{"error": ...}`.
- **Why not**: overkill for one developer with no HTTP API and no database.

### Alternative 2: Leave the agent in Infrastructure
- **Pros**: no rewrite. The assistant advised this first: a big change that risks `cache_control` and thinking round trips, with no second model to justify a port.
- **Cons**: policy stays tied to one SDK and is hard to test without it.
- **Why not**: the owner asked for the move; a turn-level port avoids the risk, because the provider details stay behind it.

### Alternative 3: Architecture tests only, or assessment only
- **Pros**: no code moves.
- **Cons**: leaves the mixed assembly as it is.
- **Why not**: the "assessment only" choice was reversed the next day.

## Consequences

### Positive
- The rules compile with no package, so Domain cannot touch IO or a model.
- The port later let `Chat.Ollama` and record/replay plug in without touching Core ([ADR-0033](0033-testing-agent-without-claude-replay-and-local-model.md)).
- Single-implementation extractor interfaces (`ISpecExtractor`, `IPinoutExtractor`) were removed in the same cleanup wave: the classes take completer delegates, and tests stub those. `IDocStore` and a few others were kept on purpose (it has a fake, and Core must not know Qdrant).

### Negative
- The dependency rule is kept by discipline. Reflection-based architecture tests were proposed and are not built (there is none in `tests/`).
- File IO stays in Core; putting it behind ports (`ICatalogSource`, `IFileCache`) was deferred.

### Risks
- A new reference can break the layering unnoticed until review; ARCHITECTURE.md and CLAUDE.md state the rule.

**Revisit if**: the catalog moves to a database or an API (then ports for file IO), or the layering is broken once in review (then architecture tests).

## Related

- Commits: 9cc2a62 (split Domain, agent policy to Core), 24c23c1 (cleanup that removed the extractor interfaces)
- Code: `src/WingBuildHandbook.Domain/`, `src/WingBuildHandbook.Core/Agent/IModelConversation.cs`, `AdvisorAgent.cs`, `ChatSession.cs`
- Docs: ARCHITECTURE.md "Layers"; [ADR-0004](0004-single-agent-hand-written-tool-loop.md), [ADR-0021](0021-core-holds-no-cloud-sdk.md)
