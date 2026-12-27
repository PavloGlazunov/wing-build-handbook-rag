# ADR-0034: OpenTelemetry: one ActivitySource in Core, opt-in OTLP, no content

**Date**: 2026-12-22
**Recorded**: 2026-12-25 (retrospective), revised 2026-12-27 after checking its claims against the code
**Status**: accepted (supersedes [ADR-0020](0020-logging-through-ilogger-only.md))
**Deciders**: Project owner, with Claude

## Context

Logging through `ILogger` ([ADR-0020](0020-logging-through-ilogger-only.md)) answers "what happened" but not "where did the time and tokens
go in one question". The roadmap ([ADR-0030](0030-roadmap-ordered-by-cost-to-test.md)) listed GenAI-convention spans for retrieval, tool calls and tokens,
with the dashboard in a container, under the $0 rule. Constraints: Core takes no cloud SDK ([ADR-0021](0021-core-holds-no-cloud-sdk.md)) and should not
take the OpenTelemetry SDK either, a run with no collector must stay quiet, and prompts, attached PDFs and answers must not leak into a telemetry store.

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

The three alternatives below were not discussed in the sessions. They are reconstructed on 2026-12-27 from the code and the repository's constraints.

### Alternative 3: A different backend
- **Pros**: Jaeger is a small single container, but it shows traces only. A Grafana stack in one image (`otel-lgtm`) also shows metrics and logs and keeps history. A cloud service (Cloud Trace, Azure Monitor and similar) needs no container.
- **Cons**: a stack that keeps history stores whatever reaches it, and it is a heavier image to run beside Qdrant and Ollama. A cloud service means an account, telemetry leaving the machine, and a possible bill, which clashes with the $0 rule of [ADR-0030](0030-roadmap-ordered-by-cost-to-test.md).
- **Why not**: the Aspire dashboard takes traces, metrics and logs in one container and keeps them in memory only. `podman/aspire.ps1` says so: restarting the container clears it. That fits the rule that telemetry must not become a store of user text, and the code already speaks OTLP, so changing the backend later costs one endpoint setting.

### Alternative 4: An Aspire AppHost
- **Pros**: one command starts the app, Qdrant and the dashboard.
- **Cons**: a new project and a hosting model for an app that is a CLI, a Blazor server and a stdio MCP server. Qdrant and Ollama already start from `podman/*.ps1`.
- **Why not**: the standalone container gives the same dashboard without changing how the hosts run.

### Alternative 5: `UseOpenTelemetry()` from Microsoft.Extensions.AI
- **Pros**: ready-made GenAI spans for an `IChatClient` or `IEmbeddingGenerator`, less code of our own.
- **Cons**: it needs the `Microsoft.Extensions.AI` package in Core, where only `Microsoft.Extensions.AI.Abstractions` is referenced today. The Claude and Ollama conversations sit behind `IModelConversation`, not `IChatClient` ([ADR-0004](0004-single-agent-hand-written-tool-loop.md)), so it would cover embeddings only and leave two span shapes. It also has an `EnableSensitiveData` switch that records prompts and completions, the thing Alternative 2 rejects.
- **Why not**: it would not reach the agent loop, where most of the time and tokens go.

## Consequences

### Positive
- A run without a collector logs no export errors and pays nothing for spans.
- Retrieval hit ids and scores are visible per question, with no text.
- Two tests pin the no-text rule: `DispatchAsync_SearchDocs_RecordsHitIdsAndScoresButNotTheQuery` and `DispatchAsync_SearchDocs_RecordsEmbeddingsSpanUnderRetrievalWithoutTheText`.

### Negative
- Metrics use a static `Meter` in Core, and the sessions record no reason. The code shows what it buys: `Telemetry` is a static helper like the `ActivitySource`, and three places in three projects record measurements (`EmbeddingExtensions`, `OllamaConversation`, `ClaudeConversation`) without receiving anything from DI. An `IMeterFactory` would need `AddMetrics` and an injected recorder in each of them.
- The price is that the `Meter` is shared by the whole process. `TelemetryTests` has to filter measurements by a model name no other test uses (`metrics-test-model`) because tests run in parallel. The OpenTelemetry skill in `.claude/skills` calls this the pattern to avoid, in favour of `IMeterFactory`.
- `cache_read` and `cache_write` token types are an extension of the GenAI convention.

### Risks
- A new span must go through the helpers in `Telemetry` and must not add text.

**Revisit if**: a long-lived deployment with real users needs content in spans (then opt-in and local), or a second `Meter` consumer needs DI.

## Related

- Commits: 2dbe076 (spans, OTLP, Aspire), 2865500 (metrics, embeddings and rerank spans)
- Code: `src/WingBuildHandbook.Core/Telemetry.cs`, `src/WingBuildHandbook.Infrastructure/TelemetryServiceCollectionExtensions.cs`, `podman/aspire.ps1`, `tests/WingBuildHandbook.Tests/Agent/TelemetryTests.cs`
- Docs: ARCHITECTURE.md "Telemetry"; [ADR-0004](0004-single-agent-hand-written-tool-loop.md), [ADR-0020](0020-logging-through-ilogger-only.md), [ADR-0021](0021-core-holds-no-cloud-sdk.md)
