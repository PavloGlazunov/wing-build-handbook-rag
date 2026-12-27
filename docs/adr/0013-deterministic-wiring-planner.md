# ADR-0013: A deterministic wiring planner over human-verified pinouts

**Date**: 2026-11-25
**Recorded**: 2026-12-25 (retrospective)
**Status**: accepted
**Deciders**: Project owner, with Claude

## Context

"Which pad does the GPS TX go to" is the most useful question the assistant gets and the most dangerous to get wrong. Left to
the model, the answer is retyped from chunks and varies between runs. Pinouts are in datasheet diagrams (ADR-0009) and the extraction
can misread small silkscreen labels.

## Decision

Each component can carry a `Pinout`: a flat list of pads, each with a function (UART TX/RX, power, ground, I2C and so on), a group such as
`UART5`, an optional voltage, a note and a hand-set `SuggestedFor` hint. A separate command, `extract-pinouts`, fills pads from the
vision cache (one extraction call per component, never a vision call) and never replaces a pinout that a person marked `verified`.
`WiringPlanner` is plain code: UART devices take the controller's UART pairs in order (a pair that the datasheet suggests for a kind of
part goes to that part), a device's TX goes to the controller's RX, power goes to a pad of the matching voltage, I2C devices share the
first I2C pair. The `plan_wiring` tool returns the plan; the prompt says wiring comes from that tool, not from chunk text.

## Alternatives Considered

### Alternative 1: Per-role structures (`uarts[]`, `powerPads[]`, `pins[]`) in the pinout
- **Why not**: a flat list with a group is simpler to extract and spends fewer union-typed parameters (ADR-0010).

### Alternative 2: Pad extraction inside `ingest`
- **Why not**: a separate command does not recompute embeddings and can be repeated for one component.

### Alternative 3: Firmware rules in code (for example "GPS goes to UART5")
- **Why not**: they differ per board; the datasheet-derived `SuggestedFor` field keeps the rule in data.

### Alternative 4: Infer a voltage for unlabelled `4V5` or `Vx` pads
- **Why not**: a review suggested it and it was rejected as unsafe, because a wrong voltage means a damaged part.

## Consequences

### Positive
- The planner gives the same plan every time, and a test on a real board pins it. It never wires the battery to a part's 5 V output and does not depend on pad order in the JSON.

### Negative
- Verification is manual and is the bottleneck (ADR-0036). Servo, ESC-signal and video wiring are not planned.

### Risks
- A wrong `verified: true` makes the plan look trustworthy; only a person sets the flag, after comparing every pad.

**Revisit if**: servo, ESC or video wiring is brought into scope, or pinout data comes from a machine-readable source.

## Related

- Commits: a05e939 (pinout model), c0502d5 (pinout extractor), fa2a4a1 (`extract-pinouts`), 55594be (planner), 42a38c9 (markdown and Mermaid rendering), d6241c3 (`plan_wiring` tool), c11387d (suggested UART), 48c88e4 and 904bda3 (pad selection fixes), d7009c1 (I2C)
- Code: `src/WingBuildHandbook.Domain/Wiring/WiringPlanner.cs`, `src/WingBuildHandbook.Domain/Catalog/Pinout.cs`, `src/WingBuildHandbook.Core/Extraction/PinoutPipeline.cs`, `PinoutExtractor.cs`
- Docs: [0009-vision-transcription-for-diagrams.md](0009-vision-transcription-for-diagrams.md), [0015-engines-return-rendered-markdown.md](0015-engines-return-rendered-markdown.md), [0036-pinout-review-page.md](0036-pinout-review-page.md)
