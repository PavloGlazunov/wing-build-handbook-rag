# ADR-0039: search_docs reports coverage gaps; the router is a hint, not a filter

**Date**: 2026-12-28
**Status**: accepted
**Deciders**: Project owner, with Claude

## Context

A question such as "pick an FC, a VTX and a regulator for 5S" needs documents from several parts, but the agent had no rule for splitting it and no way to see that a search had missed a part. One broad `search_docs` call returned the top 5 chunks, usually all from one board, and the model could not tell that the VTX was missing.
`ComponentRouter` finds the catalog parts a question names. As a filter it changed no metric (EVALS.md, 2026-12-21) and it hides the guide pages, so ADR-0018 keeps it opt-in.
The project rule is that code decides and the model explains. Judging whether a result covers the question can be done with code for the two cases we can check exactly: a named part with no result, and a part number that appears in no result.

## Decision

`search_docs` runs `SearchCoverage` on every non-empty result. When a part named in the question has no result, or a part number in the search text appears in no chunk, the result gets a `coverage` object (`complete: false`, the missing ids and terms, a hint). The model decides whether to search again; the code never repeats a search itself.
The system prompt tells the model to resolve the parts first and make one `search_docs` call per part with its `componentId`, all in one response, and to report a gap that a second search does not close. The router stays a matcher: `RouteToNamedComponent` (the filter) remains off, and the coverage check only reads `NamedIds`.
The eval gets `searchedComponents`: ids that `search_docs` must have been called with, read from the recorded tool calls.

## Alternatives Considered

### Alternative 1: Turn on the router filter
- **Pros**: one flag, no new code.
- **Cons**: no measured gain, and a filtered search hides the iNav and ELRS guide pages that answer many wiring questions.
- **Why not**: CLAUDE.md allows wiring a retrieval change only after EVALS.md shows a gain.

### Alternative 2: Let the model judge sufficiency alone
- **Pros**: no code, and it can catch gaps the check cannot.
- **Cons**: it is a prompt rule that nothing tests. The model has no list of the parts the question names, so it misses a part silently.
- **Why not**: a deterministic check gives the model the missing ids, and a test can pin it.

### Alternative 3: A score threshold for "not enough"
- **Pros**: catches weak matches as well as absent ones.
- **Cons**: Vertex and bge-m3 scores sit on different scales, so the cut-off would be a guess per provider.
- **Why not**: only exact gaps are reported.

### Alternative 4: A `searches` array in one `search_docs` call, run in parallel by the code
- **Pros**: the decomposition is enforced, not requested.
- **Cons**: it changes a strict schema that is close to the 16-nullable-parameter limit, and Claude can already issue parallel tool calls.
- **Why not**: the prompt rule plus an eval check costs less. Reopen if the eval shows the model ignoring it.

## Consequences

### Positive
- A search that skips a part is visible to the model and to the telemetry (`fpv.search.coverage_gaps`, a count only).
- The dense default (ADR-0018) does not move, and the router filter stays measurable.
- A multi-part case fails when a part was never searched, even if the answer happens to contain the right words.

### Negative
- Each cassette that holds a `search_docs` result changes shape, so the eval needs `--record` again.
- A named part with no ingested documents costs one extra search before the model reports it.

### Risks
- The router names parts by catalog aliases, so a part number that shares a token with a catalog part ("SAM-M10Q-00B" contains `m10q`) counts as naming that part. The extra hint is harmless: the model searches that part and reads the answer.
- A local model might loop on the hint. `MaxToolRounds` (12) bounds it, and `eval --local` checks it.

**Revisit if**: the recorded eval shows no gain on the multi-part cases, the hint makes the model search more without better answers, or the corpus gets sibling boards and the filter is measured again.

## Related

- Commits: none yet (local change)
- Code: `src/WingBuildHandbook.Core/Agent/SearchCoverage.cs`, `src/WingBuildHandbook.Core/Agent/AdvisorTools.cs`, `src/WingBuildHandbook.Core/Catalog/ComponentRouter.cs`, `src/WingBuildHandbook.Core/Eval/EvalScorer.cs`
- Docs: ARCHITECTURE.md "A question"; EVALS.md "multi-part questions"; [ADR-0018](0018-dense-retrieval-default-experiments-opt-in.md) (not superseded: search stays dense, and its Alternative 5 now exists as `--mode auto`, still opt-in), [ADR-0033](0033-testing-agent-without-claude-replay-and-local-model.md)
