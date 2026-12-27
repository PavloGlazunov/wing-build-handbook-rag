# ADR-0014: Flight estimates and propulsion sizing are deterministic tools

**Date**: 2026-11-25
**Recorded**: 2026-12-25 (retrospective)
**Status**: accepted
**Deciders**: Project owner, with Claude

## Context

Users ask engineering questions that no datasheet answers: how far can this build fly, how long will it stay up, which propeller and motor KV does a 1.5 kg wing need.
A public online calculator covers part of this, but it has no API, export or deep link, its full database is paid, and its data and results may not be copied.
The answer must be the same every time and checkable by a test (see ADR-0003), so it cannot come from the model's head or from a guide the model paraphrases.
The first estimator (2026-11-25) used a power-per-kilogram mission preset. The same day the owner asked for a physical model; propulsion sizing followed on 2026-12-01.

## Decision

The estimates are plain C# over public formulas in `Domain/Compatibility`, exposed as two tools. `estimate_build` uses a drag polar, an out-and-back radius into wind with a 20 % reserve, a free-space link budget with a 10 dB fade margin, and reports the limiting factor. `size_propulsion` is a separate tool and engine that works backwards from weight and wing to stall speed, wing area, thrust, propeller options, KV, current and battery capacity, from raw numbers or catalog parts. Every default and loose coefficient is listed in the result's assumptions, and air density comes from the standard atmosphere.

## Alternatives Considered

### Alternative 1: Use the external calculator
- **Pros**: an established tool with a large motor and propeller database.
- **Cons**: no way to call it, paid data, and results may not be reused.
- **Why not**: it cannot be integrated or redistributed. The project borrowed only the idea of which inputs matter. The estimator tells the user to check the motor and propeller in a dedicated calculator.

### Alternative 2: Keep the simple mission-preset model
- **Pros**: needs only weight, no wingspan or area.
- **Cons**: no wind, no radius, no link limit, no sensitivity to wing loading.
- **Why not**: the owner chose to add the physical model in the same phase. The preset stays as the fallback when span, area or cruise speed is missing.

### Alternative 3: Grow `estimate_build` to also size propulsion
- **Pros**: one tool.
- **Cons**: about a dozen more nullable arguments in a strict schema (ADR-0010), parts would become optional, and one result type would mix two kinds of answer.
- **Why not**: a second tool keeps both schemas small and both results coherent.

### Alternative 4: A guide only, the model does the arithmetic
- **Pros**: no code.
- **Cons**: numbers vary between answers and nothing tests them.
- **Why not**: it breaks the rule that code decides and the model explains.

## Consequences

### Positive
- The worked examples in `data/guides/mission-presets.md` and `data/guides/propulsion-sizing.md` are pinned by tests, so guide and code change together.
- The same question gives the same numbers, and the assumptions show what was guessed.

### Negative
- The polar estimate is noticeably more optimistic than the preset; the estimator says so in its assumptions when the two disagree widely.
- The propeller model is coarse (thrust coefficient 0.10, 0.82 drive efficiency).

### Risks
- No real flight data validates the numbers yet. The assumptions list and the verification hint in each result tell the user to confirm with a propeller calculator and a test flight.

**Revisit if**: logged flights or bench data contradict the estimates by more than the assumptions allow.

## Related

- Commits: 7bd5699 (preset estimator), 596bc43, 8363539, 1e94a4a, 6580640, b797b38 (polar, radius, link budget), 279abac (docs), 65c863a (propulsion sizing)
- Code: `src/WingBuildHandbook.Domain/Compatibility/` (`BuildEstimator`, `AeroModel`, `RoundTrip`, `LinkBudget`, `Atmosphere`, `PropulsionSizer`), `src/WingBuildHandbook.Core/Agent/AdvisorTools.cs`
- Tests: `BuildEstimatorPhysicsTests`, `PropulsionSizerTests`
- Docs: [0003-agentic-rag-over-typed-catalog.md](0003-agentic-rag-over-typed-catalog.md), [0010-strict-tool-schemas-16-nullable-budget.md](0010-strict-tool-schemas-16-nullable-budget.md), [0015-engines-return-rendered-markdown.md](0015-engines-return-rendered-markdown.md)
