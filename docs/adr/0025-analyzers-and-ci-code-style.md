# ADR-0025: Code style and analyzers are enforced by the build and CI

**Date**: 2026-11-30 (tightened 2026-12-22)
**Recorded**: 2026-12-25 (retrospective), revised 2026-12-27 after checking its claims against the code and the repository settings
**Status**: accepted
**Deciders**: Project owner, with Claude

## Context

Most of the code is written with an AI assistant, and the owner judged the quality of generated code uneven. Reading diffs for style does not scale and misses mechanical problems. The rule has to fail the build, not depend on a reviewer remembering it.

The first step, on 2026-11-30, was a style baseline: an `.editorconfig`, a `dotnet format` check in CI, and the Security analyzers as errors (e74ba32). The second, on 2026-12-22, came out of a review pass (d46e2b2). The pass found a culture bug in the wiring planner: under uk-UA the battery input range was printed with decimal commas, which breaks the project's invariant-culture rule. The same pass enabled eight more rules and fixed what they flagged.

## Decision

An `.editorconfig` at the repository root sets style and analyzer severity; it started from the one used in the dotnet/samples repository. The Security analyzer category is an error. `Directory.Build.props` turns on `TreatWarningsAsErrors`, and since 2026-12-22 also `EnforceCodeStyleInBuild`, so style rules fail the build rather than only the IDE. CI runs `dotnet format WingBuildHandbook.slnx --verify-no-changes` before the tests.

On 2026-12-22 these rules became warnings, and so build errors: CA1305, CA1310, CA1847, CA1854, CA2026 (locale and string-comparison problems) and IDE0028, IDE0300, IDE0090 (collection expressions and target-typed `new`). The commit message names the fixes they forced: ordinal `StartsWith`, invariant parsing and formatting, `JsonElement.Parse`, `TryGetValue`. IDE0005 (unused usings) stays a suggestion, because enforcing it in the build needs `GenerateDocumentationFile`. The one targeted suppression is CA5350 on the SHA-1 in `DeterministicGuid`, since UUID version 5 requires SHA-1 and it is not used for security. Tests may switch CA2026 off.

## Alternatives Considered

*Reconstructed on 2026-12-27 from the code and the commit log. The sessions did not weigh any of these at the time.*

### Alternative 1: Review and the assistant's instructions only
- **Pros**: no build friction.
- **Cons**: the culture bug stayed in the wiring planner until the 2026-12-22 review pass found it. Nothing in the build would have.
- **Why not**: this is the state the project started in, and the point of the decision is to stop depending on it.

### Alternative 2: A broad analysis mode (`AnalysisMode` Recommended or All)
- **Pros**: more coverage, and no hand-picked rule list to maintain.
- **Cons**: every existing finding becomes a build error at once, and a new SDK can add more. The noise was never measured.
- **Why not**: not tried. The eight rules were chosen because each had real findings in the code. A broader mode stays open (see "Revisit if").

### Alternative 3: Third-party analyzers (StyleCop.Analyzers, Roslynator)
- **Pros**: many more rules.
- **Cons**: an extra package that overlaps the IDE and CA rules the SDK already ships, and a second place to configure severity.
- **Why not**: the SDK rules covered the problems found so far.

### Alternative 4: IDE-only severity, without `EnforceCodeStyleInBuild`
- **Pros**: the build stays quiet.
- **Cons**: this was the setting from 2026-11-30 to 2026-12-22. The commit that enabled IDE0028, IDE0300 and IDE0090 also replaced `new List<T>()` and similar in bulk, so the earlier setting had not kept them out.
- **Why not**: a rule that only shows in the editor is not enforced for code the assistant writes.

## Consequences

### Positive
- A violation of an enabled rule fails `dotnet build` locally and the CI run of a pull request.
- `dotnet format` fixes whitespace and ordering automatically, so the check costs little.

### Negative
- Analyzers do not see everything. CA1305 flags a call such as `double.ToString(string)`, but not an interpolated `$"{v:0.#}"`; a scratch project on 2026-12-27 confirmed this. The wiring planner bug was of that second kind, so the analyzer alone would not have caught it. The `ToInvariant` helper keeps interpolated numbers culture-independent, and a wiring test that runs under uk-UA (`WiringPlannerTests`, via `CultureScope`) checks it.
- Every new analyzer rule can fail a build after an SDK update, and a diagnostic may need a documented suppression.
- Warnings as errors makes experiments slower: an unused variable stops the build.

### Risks
- CI is not a gate. On 2026-12-27 `main` had no branch protection and the repository ruleset had no rule for it, so a red pull request can still be merged. Requiring the `test` job on `main` would close this.
- A broad suppression could hide a real problem. Suppressions are rare and each carries its reason in code.

**Revisit if**: an analyzer upgrade produces more noise than value, `GenerateDocumentationFile` is turned on and IDE0005 can be enforced, or a broader `AnalysisMode` is worth its noise.

## Related

- Commits: e639c45 (`TreatWarningsAsErrors` in the solution skeleton), e74ba32 (`.editorconfig`, format check in CI, Security analyzers as errors), d46e2b2 (stricter analyzers, `EnforceCodeStyleInBuild`, the wiring planner culture fix)
- Code: `.editorconfig`, `Directory.Build.props`, `.github/workflows/ci.yml`, `src/WingBuildHandbook.Core/VectorStore/DeterministicGuid.cs`, `tests/WingBuildHandbook.Tests/Fakes/CultureScope.cs`
- Docs: `CLAUDE.md` ("Commands": `dotnet format --verify-no-changes`), [0017-testing-strategy-delegates-opt-in-integration.md](0017-testing-strategy-delegates-opt-in-integration.md)
