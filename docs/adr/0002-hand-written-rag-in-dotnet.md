# ADR-0002: Hand-written RAG pipeline in .NET 10, no RAG framework

**Date**: 2026-11-25
**Recorded**: 2026-12-25 (retrospective)
**Status**: accepted
**Deciders**: Project owner, with Claude

## Context

The project starts as an engineering assistant for fixed-wing FPV builds: component compatibility and pinout / wiring questions over
datasheets. Its first goal is to be a learning and portfolio project for RAG; the hobby domain comes second. The owner works in the
.NET ecosystem, where a hand-built RAG stack is less common than the Python one. At the start the target was .NET 8, but only the
.NET 10 runtime was installed, so the target became `net10.0` the same day.

## Decision

The pipeline (chunking, embedding, vector store, tool loop, evaluation) is written by hand in C# on `net10.0`. No RAG or agent framework
is used. `Microsoft.Extensions.AI` is referenced only for the `IEmbeddingGenerator` abstraction, which the project implements itself.

## Alternatives Considered

### Alternative 1: Python with LlamaIndex or LangChain
- **Pros**: the standard RAG route, fastest to a first result.
- **Cons**: leaves the owner's own ecosystem; the pieces stay hidden behind the framework.
- **Why not**: the aim is to understand and show every stage; staying in .NET also sets the project apart from the usual Python RAG portfolio.

### Alternative 2: Semantic Kernel or LangChain for .NET
- **Pros**: less code to write.
- **Cons**: hides the model loop and the cache and tool details that this project wants to control (see ADR-0004).
- **Why not**: listed as an anti-goal in the design spec, together with a many-project Clean Architecture layout.

## Consequences

### Positive
- Every stage is visible, testable and replaceable; the code has no framework lock-in.
- New engineering logic can live in plain C# next to its tests (see ADR-0003).

### Negative
- More code to write and maintain than with a framework (chunker, retry, evaluation harness).

### Risks
- Re-implementing solved problems; mitigated by keeping the corpus small and measuring each piece (ADR-0031).

**Revisit if**: a framework gives access to the Claude features the loop needs (prompt cache breakpoints, thinking-block round trips,
strict tools) without hiding them.

## Related

- Commits: e639c45 (skeleton, design spec and plan), aa4c3af (chunker), c144802 (ingest pipeline)
- Code: `Directory.Build.props` (`net10.0`), `src/WingBuildHandbook.Core/WingBuildHandbook.Core.csproj`
- Docs: [0003-agentic-rag-over-typed-catalog.md](0003-agentic-rag-over-typed-catalog.md), [0004-single-agent-hand-written-tool-loop.md](0004-single-agent-hand-written-tool-loop.md)
