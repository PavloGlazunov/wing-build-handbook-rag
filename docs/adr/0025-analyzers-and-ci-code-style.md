# ADR-0025: Code style and analyzers are enforced by the build and CI

**Date**: 2026-11-30 (tightened 2026-12-22)
**Recorded**: 2026-12-25 (retrospective)
**Status**: accepted
**Deciders**: Project owner, with Claude

## Context

Most of the code is written with an AI assistant, and the owner judged the quality of generated code uneven.
Style review by reading diffs does not scale and misses mechanical problems such as culture-dependent number formatting. One of those surfaced in the wiring output, where a value formatted under a Ukrainian culture used a decimal comma and broke the project's own invariant-culture rule.
The rule has to fail the build, not depend on a reviewer remembering it.

## Decision

An `.editorconfig` at the repository root sets style and analyzer severity; it started from the one used in the dotnet/samples repository. The Security analyzer category is an error. `Directory.Build.props` turns on `TreatWarningsAsErrors`, and since 2026-12-22 also `EnforceCodeStyleInBuild`, so style rules fail the build rather than only the IDE. CI runs `dotnet format WingBuildHandbook.slnx --verify-no-changes` before the tests.

On 2026-12-22 these rules became warnings, and so build errors: CA1305, CA1310, CA1847, CA1854, CA2026 (locale and string-comparison problems) and IDE0028, IDE0300, IDE0090 (collection expressions and target-typed `new`). IDE0005 (unused usings) stays a suggestion, because enforcing it in the build needs `GenerateDocumentationFile`. The one targeted suppression is CA5350 on the SHA-1 in `DeterministicGuid`, since UUID version 5 requires SHA-1 and it is not used for security. Tests may switch CA2026 off.

## Alternatives Considered

No alternative was recorded in the session history.

## Consequences

### Positive
- A style or culture mistake fails locally with `dotnet build` and in CI, so it cannot reach the main branch.
- `dotnet format` fixes whitespace and ordering automatically, so the check costs little.

### Negative
- Every new analyzer rule can fail a build after an SDK update, and a diagnostic may need a documented suppression.
- Warnings as errors makes experiments slower: an unused variable stops the build.

### Risks
- A broad suppression could hide a real problem. Suppressions are rare and each carries its reason in code.

**Revisit if**: an analyzer upgrade produces more noise than value, or `GenerateDocumentationFile` is turned on and IDE0005 can be enforced.

## Related

- Commits: e639c45 (`TreatWarningsAsErrors` in the solution skeleton), e74ba32 (`.editorconfig`, format check in CI, Security analyzers as errors), d46e2b2 (stricter analyzers, `EnforceCodeStyleInBuild`)
- Code: `.editorconfig`, `Directory.Build.props`, `.github/workflows/ci.yml`, `src/WingBuildHandbook.Core/VectorStore/DeterministicGuid.cs`
- Docs: `CLAUDE.md` ("Commands": `dotnet format --verify-no-changes`), [0017-testing-strategy-delegates-opt-in-integration.md](0017-testing-strategy-delegates-opt-in-integration.md)
