# ADR-0008: The catalog is extracted with structured outputs, then owned by people

**Date**: 2026-11-25
**Recorded**: 2026-12-25 (retrospective)
**Status**: accepted
**Deciders**: Project owner, with Claude

## Context

The compatibility rules, the estimators and the wiring planner need typed specs (cell counts, voltages, UART counts, current). Filling
30 or more entries by hand from datasheets is slow, but a model-written value can be wrong, and a hand edit must never be lost
to a later run. Batteries, motors and airframes have no datasheets worth extracting and are written by hand.

## Decision

`ingest` asks Claude, with structured outputs, to extract each component's specs into `data/catalog/<id>.json`. An existing file is never
overwritten unless `--force-catalog` is given, so hand edits are safe. The extraction schema is built in code from the C# enums and
a test checks it against the `Component` model. The extractor returns a JSON string that it validates itself. Every spec field is nullable;
null means Unknown.

## Alternatives Considered

### Alternative 1: Hand-written JSON or YAML
- **Pros**: simple and predictable.
- **Cons**: tedious beyond a few dozen components.
- **Why not**: extraction first, review by a person afterwards, is cheaper and the first draft is usually right.

### Alternative 2: A hand-maintained 300-line JSON schema (the first plan)
- **Why not**: it drifts from the C# model; building the schema from the types and pinning it with a test keeps them in step.

### Alternative 3: The extractor returns a `Component` object
- **Why not**: it would add a forward type dependency, and the extractor has to validate the output anyway.

## Consequences

### Positive
- Fast first draft of the catalog; hand edits survive re-ingest; missing data is explicit.

### Negative
- A person must review values; wrong extractions are possible.
- The extraction schema cannot carry every field: the API limits the number of union-typed (nullable) parameters, so airframe fields and some RF fields are written by hand (ADR-0010).

### Risks
- A model-written value that looks plausible; the entries are checked against the datasheet, and pinouts have a separate `verified` flag that only a person sets (ADR-0013, ADR-0036).

**Revisit if**: the schema outgrows the union limit, or catalog edits become frequent enough to need a review workflow.

## Related

- Commits: 9eca7ca (component model and catalog store), d32b4f0 (spec extractor), 9d25561 (keep the schema under 16 unions)
- Code: `src/WingBuildHandbook.Core/Extraction/SpecExtractor.cs`, `ComponentSchema.cs`; `src/WingBuildHandbook.Domain/Catalog/Component.cs`; `src/WingBuildHandbook.Core/Catalog/CatalogStore.cs`
- Docs: [0010-strict-tool-schemas-16-nullable-budget.md](0010-strict-tool-schemas-16-nullable-budget.md), [0024-content-keyed-disk-caches.md](0024-content-keyed-disk-caches.md)
