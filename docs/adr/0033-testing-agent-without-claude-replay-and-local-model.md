# ADR-0033: The agent loop is tested without Claude: record/replay and a local model

**Date**: 2026-12-20
**Recorded**: 2026-12-25 (retrospective)
**Status**: accepted
**Deciders**: Project owner, with Claude

## Context

The end-to-end eval (60 cases in `eval/questions.jsonl`) calls Claude for every case, so it costs money and is run rarely.
Most regressions are in the plumbing: tool dispatch, retrieval, grounding, retry and rollback, and the scorer. The turn-level
port ([ADR-0029](0029-domain-project-and-model-conversation-port.md)) made it possible to replace the model without touching Core. A review of the first wiring also found
the CLI creating conversations itself and pulling services out of the service provider.

## Decision

Two ways to exercise the loop with no paid call. `RecordingConversation` and `ReplayConversation` wrap `IModelConversation`.
A cassette holds the tool calls with a hash of each result, the answer text and whether the turn ended normally. On replay the
recorded calls run against the real `AdvisorTools`, so dispatch, retrieval and `GroundingCheck` are exercised and the answer
text is fixed. A changed tool result or user message is printed as `drift`. `EvalTally` counts a case that threw as attempted and
not passed and makes the exit code 1. Separately, `Chat.Ollama` implements `IModelConversation` over a local tool-calling
model (`qwen3:8b`) for `chat --local` and `eval --local`; it checks plumbing only, and `--local --record` is refused so that
cassettes hold only Claude's answers. Objects with per-run state come from factories (`ClaudeAdvisor.CreateConversation`, `OllamaConversationFactory`), not a service locator.

## Alternatives Considered

### Alternative 1: Record and replay at the HTTP level
- **Pros**: also covers the Claude client code.
- **Cons**: ties cassettes to the wire format of the SDK.
- **Why not**: the plan named it as the other option; the session history does not record why it was not chosen.

### Alternative 2: A larger local model (`qwen3:14b`)
- **Pros**: kept Ukrainian and refused off-topic questions correctly.
- **Cons**: still ignored search results, and took about 20 minutes per case.
- **Why not**: the problem was not model size. `qwen3:8b` is enough for plumbing and about 2.5 times faster. A 30b mixture model was not tried (it needs more memory).

### Alternative 3: A service locator for conversations in the CLI
- **Pros**: less wiring.
- **Cons**: hidden dependencies; host code building `new ClaudeConversation(...)` itself.
- **Why not**: rejected in review. Hosts call a factory in Infrastructure instead.

## Consequences

### Positive
- Plumbing regressions are found for $0; replay cannot change the scorer's verdict, it guards the path to it.
- A new `IModelConversation` implementation needed no change in Core.

### Negative
- Replay cannot judge answer quality. After a prompt, tool or model change the cases must be recorded again.
- A small model's numbers are not a baseline and must never be reported as one.
- No cassette is committed in the repository at the time of writing (there is no `eval/cassettes/`), so replay reports `SKIP` for every case until a recording is made.

### Risks
- Ollama silently cuts the start of an over-long prompt; a prompt reaching 95 % of `NumCtx` ends the turn with a hint.

**Revisit if**: cassettes are committed and drift becomes frequent, or a local model good enough to measure quality appears.

## Related

- Commits: dbc3ba3 (record/replay, local Ollama chat model)
- Code: `src/WingBuildHandbook.Core/Eval/` (`RecordingConversation`, `ReplayConversation`, `EvalTally`), `src/WingBuildHandbook.Chat.Ollama/`, `src/WingBuildHandbook.Cli/Conversations.cs`, `src/WingBuildHandbook.Infrastructure/Claude/ClaudeAdvisor.cs`
- Docs: ARCHITECTURE.md "Evaluation"; [ADR-0017](0017-testing-strategy-delegates-opt-in-integration.md), [ADR-0030](0030-roadmap-ordered-by-cost-to-test.md)
