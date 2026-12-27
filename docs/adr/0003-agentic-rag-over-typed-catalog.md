# ADR-0003: Agentic RAG over a typed component catalog: code decides, the model explains

**Date**: 2026-11-25
**Recorded**: 2026-12-25 (retrospective)
**Status**: accepted
**Deciders**: Project owner, with Claude

## Context

Typical questions are "does this ESC fit that flight controller", "which pad is TX2", "how far can this build fly". A datasheet states no
comparable "40 km range"; choosing parts means enumerating candidates and comparing attributes, and one question often spans two or
more components, which a single embedded query mixes up. An engineering answer must also be the same every time and checkable by a test.

## Decision

Retrieval over documents (`search_docs`) is one tool next to a typed JSON catalog and deterministic C# engines. The model picks which tool
to call and words the result; compatibility rules, the estimators and the wiring planner are plain code. A missing catalog field gives
the verdict `Unknown`, never `Fail` and never a guess. Both the retrieval part and the catalog part exist from the first version.

## Alternatives Considered

### Alternative 1: Classic retrieve-then-generate
- **Pros**: simplest pipeline.
- **Cons**: a question about two or more components gets one mixed embedding.
- **Why not**: part selection and comparison do not fit a single retrieval step.

### Alternative 2: Agentic retrieval only, no catalog
- **Pros**: no schema to maintain.
- **Cons**: weak at selecting and comparing parts.
- **Why not**: the model would have to read prose and decide compatibility itself.

### Alternative 3: Structured catalog only, no document search
- **Pros**: fully deterministic.
- **Cons**: about twice the work, and the spec schema keeps shifting.
- **Why not**: pinouts, procedures and guides are only in documents.

### Alternative 4: Build the document part first, add the catalog in a later phase
- **Why not**: a hybrid from day one was chosen so that selection and rules are part of the design, not retrofitted.

## Consequences

### Positive
- Answers to rule-shaped questions are reproducible and unit-tested; the model cannot invent a verdict.
- `Unknown` carries `MissingFields` (component id and catalog field), so a gap in the data is visible and fixable.

### Negative
- The catalog needs upkeep; each new kind of check is code, not a prompt change.

### Risks
- The model can still misword a correct result. Two things limit that: engine output is rendered as markdown and shown verbatim (ADR-0015), and the grounding check (ADR-0011) runs on every answer.

**Revisit if**: a rule cannot be written as a function over the catalog.

## Related

- Commits: 610fb10 (compatibility checker), 7bd5699 (mission presets and estimator), b11519b (advisor tools)
- Code: `src/WingBuildHandbook.Domain/Compatibility/CompatibilityChecker.cs`, `CompatibilityIssue.cs`; `src/WingBuildHandbook.Core/Agent/ToolSchemas.cs` (tools: `find_components`, `get_component`, `check_compatibility`, `estimate_build`, `size_propulsion`, `plan_wiring`, `search_docs`)
- Docs: ARCHITECTURE.md, Decisions section; [0008-catalog-from-structured-outputs.md](0008-catalog-from-structured-outputs.md), [0014-deterministic-flight-estimates-and-propulsion-sizing.md](0014-deterministic-flight-estimates-and-propulsion-sizing.md)
