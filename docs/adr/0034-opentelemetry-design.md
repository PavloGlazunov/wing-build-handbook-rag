# ADR-0034: OpenTelemetry: one ActivitySource in Core, opt-in OTLP, no content

**Date**: 2026-12-22
**Recorded**: 2026-12-25 (retrospective)
**Status**: accepted (supersedes [ADR-0020](0020-logging-through-ilogger-only.md))
**Deciders**: Project owner, with Claude

## Context

Logging through `ILogger` ([ADR-0020](0020-logging-through-ilogger-only.md)) answers "what happened" but not "where did the time and tokens
go in one question". The roadmap ([ADR-0030](0030-roadmap-ordered-by-cost-to-test.md)) listed GenAI-convention spans for retrieval, tool calls and tokens,
with a local dashboard, under the $0 rule. Constraints: Core takes no package ([ADR-0021](0021-core-holds-no-cloud-sdk.md)), a run with no
collector must stay quiet, and prompts, attached PDFs and answers must not leak into a telemetry store.

## Decision

`Core/Telemetry` holds the one `ActivitySource` and `Meter` (`WingBuildHandbook`). Both are part of the runtime, so Core adds no
package. The OpenTelemetry packages and the exporter live in Infrastructure (`AddWingBuildHandbookTelemetry`). Spans follow the
GenAI conventions (`invoke_agent`, `chat`, `execute_tool`, `retrieval`, `embeddings`, `rerank`) and carry names, counts, ids, scores
and tokens only. Export is on only when `OTEL_EXPORTER_OTLP_ENDPOINT` is set, one `UseOtlpExporter` for traces, metrics and logs.
A `chat` span ends before its tool calls start, so tool spans are siblings. The CLI never starts its host, so it creates the
providers itself. The dashboard is the standalone Aspire container (`podman/aspire.ps1`), with no AppHost. Prompt and answer
content is not recorded, not even behind a flag. GenAI metrics (`gen_ai.client.operation.duration`, `gen_ai.client.token.usage`) come from the static runtime `Meter`.

## Alternatives Considered

### Alternative 1: ASP.NET Core instrumentation for the web app
- **Pros**: request spans.
- **Cons**: needs a framework reference in Infrastructure and the CLI; a Blazor circuit adds SignalR noise.
- **Why not**: little value for the cost. Listed as "not done, on purpose".

### Alternative 2: Record content (prompts, answers) behind a flag
- **Pros**: debugging, turning real traffic into eval cases, analysing grounding failures.
- **Cons**: user questions and attached PDFs would land in a backend with other retention; size grows quickly if history is written each round; prompt injection from a PDF would sit in traces; it breaks the invariant that spans hold no text (a test asserts it).
- **Why not**: not for this project now. A `Telemetry:CaptureContent` flag, off by default and local only, is a possible future step, not implemented. Cassettes from `eval --record` already serve debugging.

### Alternative 3: Another backend, or an Aspire AppHost
- **Pros**: not evidenced.
- **Cons**: not evidenced.
- **Why not**: the session history shows no other backend was weighed; the standalone dashboard was taken because it needs one container.

## Consequences

### Positive
- A run without a collector logs no export errors and pays nothing for spans.
- Retrieval hit ids and scores are visible per question, with no text.

### Negative
- Metrics use a static `Meter` in Core. The session history records no reason; it matches Core taking no package, and deviates from the `IMeterFactory` guidance of the OpenTelemetry skill.
- `cache_read` and `cache_write` token types are an extension of the GenAI convention.

### Risks
- A new span must go through the helpers in `Telemetry` and must not add text.

**Revisit if**: a long-lived deployment with real users needs content in spans (then opt-in and local), or a second `Meter` consumer needs DI.

## Related

- Commits: 2dbe076 (spans, OTLP, Aspire), 2865500 (metrics, embeddings and rerank spans)
- Code: `src/WingBuildHandbook.Core/Telemetry.cs`, `src/WingBuildHandbook.Infrastructure/TelemetryServiceCollectionExtensions.cs`, `podman/aspire.ps1`
- Docs: ARCHITECTURE.md "Telemetry"; [ADR-0020](0020-logging-through-ilogger-only.md), [ADR-0021](0021-core-holds-no-cloud-sdk.md)
