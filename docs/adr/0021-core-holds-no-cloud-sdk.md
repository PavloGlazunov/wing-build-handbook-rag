# ADR-0021: Core holds no cloud SDK

**Date**: 2026-11-30
**Recorded**: 2026-12-25 (retrospective)
**Status**: accepted
**Deciders**: Project owner, with Claude

## Context

The first layout had one Core project that referenced the Anthropic SDK, the Vertex and Google auth packages and the Qdrant client, next to the deterministic engines.
The engines did not use those packages, but the compiler could not guarantee it, so the dependency rule lived only in discipline.
The owner rejected a first plan that moved the engines but not the interfaces, and asked whether interfaces could be declared in the inner layer and implemented in another.

## Decision

Core references no cloud SDK: no Anthropic, Google or Qdrant package. Infrastructure holds the Claude tool loop, the Qdrant store and the DI registration. Core sees the outside through ports (`IEmbeddingGenerator` from `Microsoft.Extensions.AI.Abstractions`, `IDocStore`, later `IReranker` and `IModelConversation`) and through delegates: `SpecExtractor`, `PinoutExtractor` and `DiagramDescriber` take a completer function instead of a client. A provider-neutral `EmbeddingPurpose` replaces Vertex task types. Local libraries that need no abstraction (PdfPig, PDFtoImage, Markdig) stay in Core. Interfaces with a single implementation and no fake are removed; `ISpecExtractor` and `IPinoutExtractor` went in the 2026-12-03 cleanup, while `IDocStore` stays because it has a fake and Core must not know Qdrant.

## Alternatives Considered

### Alternative 1: Three or four Infrastructure projects (Google, Qdrant, Claude)
- **Pros**: strict isolation per vendor.
- **Cons**: about 3.6k lines of code at the time.
- **Why not**: judged overkill then. It was reversed in part on 2026-12-02, when embedding providers became separate adapter projects at the owner's request (ADR-0028).

### Alternative 2: An `IDiagramDescriber` interface
- **Pros**: the usual mocking seam.
- **Cons**: the class already takes a delegate, which is enough to stub.
- **Why not**: dropped during implementation.

### Alternative 3: Abstractions over PDF loading
- **Pros**: Core would hold no third-party library at all.
- **Cons**: PdfPig, PDFtoImage and Markdig are local and managed or native libraries, not services.
- **Why not**: the abstraction would add code and no second implementation.

## Consequences

### Positive
- Domain and Core engines run and test with no credentials and no network.
- A new cloud dependency has an obvious home: the port in Core, the implementation in Infrastructure.

### Negative
- Delegates for Claude calls are less discoverable than an interface, and hosts must wire them.

### Risks
- Nothing enforces the rule except review: no architecture test exists. A reference to a cloud package in Core would compile.

**Revisit if**: an architecture test is added, or a second implementation makes a delegate worth turning into an interface.

## Related

- Commits: dec68cb (Core/Infrastructure split), 24c23c1 (single-implementation interfaces removed), 9cc2a62 (Domain split)
- Code: `src/WingBuildHandbook.Core/WingBuildHandbook.Core.csproj`, `src/WingBuildHandbook.Infrastructure/`, `src/WingBuildHandbook.Infrastructure/Claude/ClaudeCompleters.cs`
- Docs: `ARCHITECTURE.md` ("Layers"), [0004-single-agent-hand-written-tool-loop.md](0004-single-agent-hand-written-tool-loop.md), [0028-embedding-providers-as-adapter-projects.md](0028-embedding-providers-as-adapter-projects.md), [0029-domain-project-and-model-conversation-port.md](0029-domain-project-and-model-conversation-port.md)
