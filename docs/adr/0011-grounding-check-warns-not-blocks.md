# ADR-0011: A deterministic grounding check that warns and retries only on bad citations

**Date**: 2026-11-25
**Recorded**: 2026-12-25 (retrospective; the retry policy was added on 2026-12-02)
**Status**: accepted
**Deciders**: Project owner, with Claude

## Context

In a live chat the agent kept repeating an over-general claim (a UART described as 5 V tolerant) and cited pages that did not say
it. A wrong pad name is a wrong solder joint, so invented citations and pad names matter. Checking whether a cited page really
supports a claim is a semantic task for another model, which costs money on every answer.

## Decision

Code checks each answer against what the tools returned in the conversation: every `[source p.N]` citation must point at a retrieved
page, and every pad-like name (`TX5`, `UART2`, `4V5`) must occur in retrieved text or in tool output such as the wiring plan. Voltages,
currents and component ids are checked against all tool results and what the user wrote. The answer is never rewritten: the web chat
shows a warning line and the eval counts an `ungr` column that does not affect pass or fail. Only an unresolved citation triggers one
retry, and its result replaces the first answer only if it ended normally with fewer unresolved citations. Retrieved chunks are kept for the whole conversation.

## Alternatives Considered

### Alternative 1: An LLM judge for semantic support
- **Cons**: costs money on every answer, slower, and hard to test.
- **Why not**: deliberately out of scope for a check that must be cheap and deterministic.

### Alternative 2: Retry on every flagged answer
- **Cons**: each retry costs another full model call (roughly 10 to 20 seconds and 15 to 20 cents on the large model, estimated at the time).
- **Why not**: pads, numbers and ids can be false alarms, for example a number the model computed itself; unresolved citations are rarer and clearer.

## Consequences

### Positive
- Invented citations and pad names are caught for no model cost; the check is unit-tested.

### Negative
- It cannot tell whether a correctly cited page says what the answer claims.
- A computed number can show up as a warning.

### Risks
- Users may read an absent warning as proof; the text of the warning says only that the item was not found in the retrieved sources.

**Revisit if**: the eval shows wrong claims that pass the check often enough to justify a judge model.

## Related

- Commits: b618f9c (flag citations and pad names the retrieved chunks do not support), 863c551 (guards for answers and uploads, citation retry)
- Code: `src/WingBuildHandbook.Core/Agent/GroundingCheck.cs`, `AdvisorAgent.cs`; `src/WingBuildHandbook.Web/Components/Pages/Chat.razor`; `src/WingBuildHandbook.Cli/Commands/EvalCommand.cs`
- Docs: [0027-attached-pdf-is-untrusted.md](0027-attached-pdf-is-untrusted.md), [0004-single-agent-hand-written-tool-loop.md](0004-single-agent-hand-written-tool-loop.md)
