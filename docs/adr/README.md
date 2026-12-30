# Architecture Decision Records

Decisions that shaped WingBuildHandbook, each with its context, the alternatives that were rejected and the consequences.
Format: [template.md](template.md) (Michael Nygard's lightweight ADR). Rules: [ADR-0001](0001-record-architecture-decisions.md).

ADRs 0002 to 0036 were reconstructed on 2026-12-25 from the coding-session history, the commit log and the current code. Their `Date` is when the
decision was made; the `Recorded` line marks them as retrospective. Where the history gives no reason or no alternative, the ADR says so.

| ADR | Title | Status | Date |
|-----|-------|--------|------|
| [0001](0001-record-architecture-decisions.md) | Record architecture decisions | accepted | 2026-12-25 |
| [0002](0002-hand-written-rag-in-dotnet.md) | Hand-written RAG pipeline in .NET 10, no RAG framework | accepted | 2026-11-25 |
| [0003](0003-agentic-rag-over-typed-catalog.md) | Agentic RAG over a typed component catalog: code decides, the model explains | accepted | 2026-11-25 |
| [0004](0004-single-agent-hand-written-tool-loop.md) | One agent with a hand-written tool loop; no IChatClient, SDK tool runner or agent framework | accepted | 2026-11-25 |
| [0005](0005-local-runtime-vertex-embeddings.md) | Run everything locally; embeddings from Vertex AI `gemini-embedding-001` | accepted | 2026-11-25 |
| [0006](0006-qdrant-in-podman-deterministic-ids.md) | Qdrant in Podman, with deterministic chunk ids and idempotent ingest | accepted | 2026-11-25 |
| [0007](0007-hand-collected-corpus-pdfs-not-in-git.md) | Hand-collected corpus; vendor PDFs stay out of git | accepted | 2026-11-25 |
| [0008](0008-catalog-from-structured-outputs.md) | The catalog is extracted with structured outputs, then owned by people | accepted | 2026-11-25 |
| [0009](0009-vision-transcription-for-diagrams.md) | Diagram pages are transcribed with Claude vision at ingest | accepted | 2026-11-25 |
| [0010](0010-strict-tool-schemas-16-nullable-budget.md) | Strict tool schemas within the API's 16 union-typed parameter limit | accepted | 2026-11-25 |
| [0011](0011-grounding-check-warns-not-blocks.md) | A deterministic grounding check that warns and retries only on bad citations | accepted | 2026-11-25 |
| [0012](0012-prompt-cache-layout-and-pricing.md) | Prompt-cache layout, configurable prices, and no answer cache | accepted | 2026-11-25 |
| [0013](0013-deterministic-wiring-planner.md) | A deterministic wiring planner over human-verified pinouts | accepted | 2026-11-25 |
| [0014](0014-deterministic-flight-estimates-and-propulsion-sizing.md) | Flight estimates and propulsion sizing are deterministic tools | accepted | 2026-11-25 |
| [0015](0015-engines-return-rendered-markdown.md) | Engines return rendered markdown that the model shows verbatim | accepted | 2026-12-01 |
| [0016](0016-blazor-server-web-ui.md) | Blazor Server for the web UI, over shared DI | accepted | 2026-11-25 |
| [0017](0017-testing-strategy-delegates-opt-in-integration.md) | Tests stub Claude through delegates; integration tests are opt-in | accepted | 2026-11-25 |
| [0018](0018-dense-retrieval-default-experiments-opt-in.md) | Dense retrieval is the default; experiments that do not win stay opt-in | accepted | 2026-11-25 |
| [0019](0019-claude-on-vertex-one-client-factory.md) | Claude on Vertex by default, one client factory for four platforms | accepted | 2026-11-26 |
| [0020](0020-logging-through-ilogger-only.md) | Diagnostics go through ILogger only | superseded by [0034](0034-opentelemetry-design.md) | 2026-11-30 |
| [0021](0021-core-holds-no-cloud-sdk.md) | Core holds no cloud SDK | accepted | 2026-11-30 |
| [0022](0022-english-query-for-search-docs.md) | `search_docs` embeds an English query the model writes | accepted | 2026-11-30 |
| [0023](0023-own-retries-instead-of-polly.md) | Own retries instead of Polly; transient failures are marked unavailable | accepted | 2026-11-30 |
| [0024](0024-content-keyed-disk-caches.md) | Disk caches are keyed by content and store only validated results | accepted | 2026-11-30 |
| [0025](0025-analyzers-and-ci-code-style.md) | Code style and analyzers are enforced by the build and CI | accepted | 2026-11-30 |
| [0026](0026-attached-pdf-lives-in-conversation.md) | An attached PDF lives in the conversation only | accepted | 2026-12-01 |
| [0027](0027-attached-pdf-is-untrusted.md) | Attached PDF text is untrusted at every step | accepted | 2026-12-02 |
| [0028](0028-embedding-providers-as-adapter-projects.md) | Embedding providers as adapter projects, one collection each | accepted | 2026-12-02 |
| [0029](0029-domain-project-and-model-conversation-port.md) | A Domain project, and agent policy in Core behind a turn-level IModelConversation | accepted | 2026-12-03 |
| [0030](0030-roadmap-ordered-by-cost-to-test.md) | The roadmap is ordered by cost to test: local and $0 first | accepted | 2026-12-17 |
| [0031](0031-labelled-retrieval-set-first.md) | A labelled retrieval set is measured before anything is wired in | accepted | 2026-12-17 |
| [0032](0032-short-contextual-chunk-header.md) | A short contextual chunk header, applied only to the embedded text | accepted | 2026-12-19 |
| [0033](0033-testing-agent-without-claude-replay-and-local-model.md) | The agent loop is tested without Claude: record/replay and a local model | accepted | 2026-12-20 |
| [0034](0034-opentelemetry-design.md) | OpenTelemetry: one ActivitySource in Core, opt-in OTLP, no content | accepted (supersedes [0020](0020-logging-through-ilogger-only.md)) | 2026-12-22 |
| [0035](0035-stdio-mcp-server.md) | A stdio MCP server over the same tool schemas | accepted | 2026-12-22 |
| [0036](0036-pinout-review-page.md) | The pinout review page is a Development-only tool that writes one flag | accepted | 2026-12-23 |
| [0037](0037-inav-target-cross-check.md) | A pinout is cross-checked against the iNav target files, as a dev-time command | accepted | 2026-12-27 |
| [0038](0038-pdf-tables-lattice.md) | Ruled PDF tables are read as markdown by a lattice detector, opt-in | accepted | 2026-12-27 |
| [0039](0039-search-coverage-hint-router-as-hint.md) | search_docs reports coverage gaps; the router is a hint, not a filter | accepted | 2026-12-28 |
