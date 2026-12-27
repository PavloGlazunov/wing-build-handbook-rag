# ADR-0020: Diagnostics go through ILogger only

**Date**: 2026-11-30
**Recorded**: 2026-12-25 (retrospective)
**Status**: superseded by [ADR-0034](0034-opentelemetry-design.md)
**Deciders**: Project owner, with Claude

## Context

In the 2026-11-30 session that added logging, the question came up whether to add OpenTelemetry for tracing the agent loop.
The project was a local, single-user tool: a CLI and a web app run by its owner. Observability had so far meant `--debug` printing token usage after a turn.
OpenTelemetry needs a collector or backend to be useful, and none was running.

## Decision

Diagnostics use `ILogger` with the console as the only sink. The agent logs at Debug per round and per tool call, and at Information once per turn with a summary; `chat --debug` still prints token usage and cost per turn. No tracing or metrics library is added.

## Alternatives Considered

### Alternative 1: OpenTelemetry traces and metrics
- **Pros**: spans per turn, tool call and retrieval; standard GenAI conventions.
- **Cons**: it needs a separate backend, which a local single-user app does not have.
- **Why not**: at the time, plain console logging was judged enough. The reason disappeared once a collector could run as a free local container.

## Consequences

### Positive
- No extra packages or moving parts.
- The Core logging code uses only the `Microsoft.Extensions.Logging` abstractions.

### Negative
- No view of a whole turn: latency, token use and retrieval scores had to be read from log lines.

### Risks
- No problem with this choice was recorded in the session history.

**Superseded**: on 2026-12-22 OpenTelemetry was added as an opt-in export (OTLP, with a local Aspire dashboard container), because the roadmap rule "everything must be testable locally for free" (ADR-0030) removed the backend cost. `ILogger` is still the logging API; its output now travels over the same OTLP endpoint when one is set. See ADR-0034.

**Revisit if**: not applicable; replaced by ADR-0034.

## Related

- Commits: dec68cb (logging added in the Core/Infrastructure split), cc212e7, 2dbe076 (OpenTelemetry, which supersedes this)
- Code: `src/WingBuildHandbook.Core/Agent/AdvisorAgent.cs`, `src/WingBuildHandbook.Core/Agent/AdvisorTools.cs`, `src/WingBuildHandbook.Infrastructure/Claude/ClaudeConversation.cs`
- Docs: [0030-roadmap-ordered-by-cost-to-test.md](0030-roadmap-ordered-by-cost-to-test.md), [0034-opentelemetry-design.md](0034-opentelemetry-design.md)
