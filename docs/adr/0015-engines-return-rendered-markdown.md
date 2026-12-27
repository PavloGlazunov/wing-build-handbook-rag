# ADR-0015: Engines return rendered markdown that the model shows verbatim

**Date**: 2026-12-01
**Recorded**: 2026-12-25 (retrospective)
**Status**: accepted
**Deciders**: Project owner, with Claude

## Context

The wiring planner (2026-11-25) already returned a markdown table and a Mermaid diagram. The propulsion sizer produces about thirty numbers in several tables.
If the model retypes them, it can drop or alter a digit, and `GroundingCheck` would not notice: it checks that a number appears in some tool result, not that it is in the right place (ADR-0011).
The layout also varied from answer to answer, and unrounded doubles wasted tokens.

## Decision

An engine whose answer is a table renders it in C#: `PropulsionSizingRenderer` and `WiringPlanRenderer` in `Domain`. The tool result carries the finished text, for example `{markdown, sizing (rounded), unknownIds}` for `size_propulsion` and `{markdown, mermaid, unknownIds}` for `plan_wiring`. The tool description and the system prompt tell the model to show that markdown verbatim and only relay the assumptions and hints. The engine keeps full precision; only the copy sent to the model is rounded.

## Alternatives Considered

### Alternative 1: Return numbers and let the model format them
- **Pros**: the answer is phrased freely and the result is smaller.
- **Cons**: retyped numbers can be wrong without a warning, the format drifts between answers, and unrounded values cost tokens.
- **Why not**: engineering numbers are exactly what the project promises to get right (ADR-0003). Rendering them in code makes a copy error impossible and a layout change a code change with a test.

## Consequences

### Positive
- Tables are identical on every run and covered by renderer tests (`PropulsionSizingRendererTests`, `WiringPlanRendererTests`).
- `plan_wiring` output is added to the text `GroundingCheck` accepts, so a rendered table does not raise false warnings.
- A rounded copy for the model saves tokens, and the full-precision result stays in the engine.

### Negative
- The model has less freedom to adapt the presentation to the question.
- A number the model computes itself (outside the tables) is still unchecked beyond a warning; only a pack voltage derived from the cell count passes the grounding check silently.

### Risks
- The model may ignore the "verbatim" instruction. The system prompt repeats it per tool, and the end-to-end eval cases for wiring check the expected pad names.

**Revisit if**: a client needs structured values rather than text (the MCP host returns the same shape today).

## Related

- Commits: 42a38c9 (wiring markdown and Mermaid), d6241c3 (`plan_wiring`), 65c863a (`size_propulsion`)
- Code: `src/WingBuildHandbook.Domain/Compatibility/PropulsionSizingRenderer.cs`, `src/WingBuildHandbook.Domain/Wiring/WiringPlanRenderer.cs`, `src/WingBuildHandbook.Core/Agent/AdvisorTools.cs`, `src/WingBuildHandbook.Core/Agent/SystemPrompt.cs`
- Docs: [0011-grounding-check-warns-not-blocks.md](0011-grounding-check-warns-not-blocks.md), [0013-deterministic-wiring-planner.md](0013-deterministic-wiring-planner.md), [0014-deterministic-flight-estimates-and-propulsion-sizing.md](0014-deterministic-flight-estimates-and-propulsion-sizing.md)
