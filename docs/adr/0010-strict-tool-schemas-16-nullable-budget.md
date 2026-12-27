# ADR-0010: Strict tool schemas within the API's 16 union-typed parameter limit

**Date**: 2026-11-25
**Recorded**: 2026-12-25 (retrospective; extended on 2026-12-01 and 2026-12-02)
**Status**: accepted
**Deciders**: Project owner, with Claude

## Context

Structured outputs and strict tools compile a JSON schema, and the API rejects a schema with more than 16 union-typed
(nullable) parameters. The first real ingest hit this with a 400 error. The limit also applies to all strict tools together, not per
tool. A nullable field is the natural way to say "not given", so the budget is tight.

## Decision

Every tool property is required, and optional ones are nullable, so the model always sends the full shape. The extraction schema
carries only fields that appear in datasheets, and separate extraction calls (for example `PinoutSchema`) have their own schema.
Tests fail when a schema or all tools together exceed 16 unions. A newer numeric argument is a plain number with a stated "not given"
value (for example `temperatureC` 15 means the standard temperature for the altitude), and `platform` is a plain enum with an
`Unspecified` member, so neither spends budget.

## Alternatives Considered

### Alternative 1: One extraction schema per component type
- **Cons**: the type must be known first, which costs an extra call, and it needs more code.
- **Why not**: not worth the extra call and code for this corpus.

### Alternative 2: Non-nullable fields with a sentinel such as -1 for "unknown"
- **Cons**: breaks the rule that null means Unknown and pushes the model to invent a number.
- **Why not**: kept only for the few tool arguments where "not given" has a safe meaning (see Decision).

## Consequences

### Positive
- No surprise 400 from the API; the model always sends a complete argument object.

### Negative
- A user who really states 15 °C at altitude gets the standard atmosphere instead, which is the rarer case; this was found in a review (the pair 15 °C and 2000 m gave the wrong air density).
- New fields compete for a small budget; RF fields and the airframe fields are filled by hand.

### Risks
- The limit may change on the API side; the tests encode today's value.

**Revisit if**: the limit changes, or a tool needs a truly optional structured argument.

## Related

- Commits: 9d25561 (keep the extraction schema under 16 union parameters), b797b38 (`estimate_build` with wind and radio power), 65c863a (propulsion sizing and air density)
- Code: `src/WingBuildHandbook.Core/Agent/ToolSchemas.cs` (`NoTemperatureC`); `src/WingBuildHandbook.Core/Extraction/ComponentSchema.cs`, `PinoutSchema.cs`; tests `ComponentSchemaTests`, `PinoutExtractorTests`, `EstimateBuildToolTests`
- Docs: ARCHITECTURE.md, Decisions section; [0008-catalog-from-structured-outputs.md](0008-catalog-from-structured-outputs.md)
