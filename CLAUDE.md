# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## What this is

RAG assistant for fixed-wing FPV builds (iNav / ArduPlane): component selection, compatibility, pinout / wiring.
.NET 10, C#. Core idea: **code decides, the LLM explains and cites.** Compatibility rules, the build estimator and
the wiring planner are deterministic C#; Claude only calls them as tools and phrases the answer. Keep new
engineering logic in deterministic code with tests, not in the system prompt.

Users talk to it in Ukrainian; eval questions and expected answers are Ukrainian, code and docs are English.

## Commands

```powershell
dotnet build
dotnet test                                                     # what CI runs (windows-latest, Release)
dotnet format --verify-no-changes                               # .editorconfig: UTF-8 BOM, sorted usings; `dotnet format` fixes
dotnet test --filter "FullyQualifiedName~WiringPlannerTests"    # one class
dotnet test --filter "FullyQualifiedName~WiringPlannerTests.MethodName"

.\podman\qdrant.ps1                                             # local Qdrant (gRPC 6334)
.\podman\ollama.ps1 [-Gpu] [-Model bge-m3[,qwen3:8b]]            # optional local embeddings and chat model, Ollama on 11434
.\podman\rerank.ps1 [-Model BAAI/bge-reranker-v2-m3] [-Port 8089]  # optional local cross-encoder (text-embeddings-inference, CPU)
.\podman\aspire.ps1                                             # optional Aspire dashboard (UI 18888, OTLP 4317); telemetry is on only while OTEL_EXPORTER_OTLP_ENDPOINT is set
dotnet run --project src/WingBuildHandbook.Cli -- <command>       # no args = usage
dotnet run --project src/WingBuildHandbook.Web                    # Blazor chat, http://localhost:5099
dotnet run --project src/WingBuildHandbook.Mcp -- --Data:Root=<abs path to data>   # MCP server over stdio; try it: npx @modelcontextprotocol/inspector dotnet run --project src/WingBuildHandbook.Mcp -- --Data:Root=<abs path>
```

CLI commands: `ingest [--force-catalog] [--vision-all] [--force-embed] [--chunking structural|semantic] [--semantic-percentile 90] [--tables]`, `extract-pinouts [--component <id>] [--force]`, `check-targets [--component <id>]`,
`search "<q>" [--component <id>] [--type ...] [--top 5] [--mode dense|hybrid|auto] [--rerank]`, `chat [--debug] [--local]`,
`eval [--only id1,id2] [--verbose] [--record|--replay] [--local] [--cassettes dir]`, `eval-retrieval [--mode dense|hybrid|auto] [--top 5] [--no-diagrams] [--rerank] [--route] [--expand] [--expand-sparse] [--report f.md]`.

Cost awareness: `ingest` (vision on first run), `extract-pinouts`, `chat`, `eval` call Claude and cost money — use
`eval --only <ids>` for targeted runs; `eval --replay` calls no model (see **Eval**), `chat --local` / `eval --local` call only the local Ollama model. `search` and `eval-retrieval` use embeddings only. Unit tests call nothing external.

Opt-in integration tests (`SkippableFact`): `FPV_QDRANT_TEST=1` + running Qdrant; `FPV_VERTEX_TEST=1` +
`FPV_GCP_PROJECT` + ADC (`gcloud auth application-default login`); `FPV_OLLAMA_TEST=1` + the Ollama container with bge-m3; `FPV_OLLAMA_CHAT_TEST=1` + the container with a tool-calling model (`qwen3:8b`); `FPV_RERANK_TEST=1` + `.\podman\rerank.ps1`.

## Configuration

`src/WingBuildHandbook.Cli/appsettings.json` + user secrets + env vars (CLI also accepts `--Gcp:*`, `--Embeddings:*`, `--Ollama:*`, `--Bedrock:*`, `--Foundry:*`, `--Rerank:*`, `--Qdrant:*`,
`--Claude:*`, `--Data:*` args). Web reads the same user secrets. Sections: `Embeddings` (`Provider` = `Vertex` default or
`Ollama`), `Gcp` (Vertex embeddings, `gemini-embedding-001`, 768 dims), `Ollama` (local `bge-m3`, 1024 dims, its own
`Collection` `fpv_docs_bge_m3`; `Dimensions` is checked on every response), `Qdrant` (collection `fpv_docs_v2` for Vertex;
`VectorSize` is not configured, DI takes it from the active provider, and for Ollama also the collection), `Claude` (`Provider` = `Vertex` default,
`Anthropic`, `Bedrock` or `Foundry`; `Region` is Vertex only; `Model`, optional `Pricing`), `OllamaChat` (local chat model for `--local`: `Endpoint`, `Model` default `qwen3:8b`, `NumCtx` 16384, `Temperature`, optional `Think`), `Bedrock` (`Region`, key `Bedrock:ApiKey` secret), `Foundry` (`Resource`, key `Foundry:ApiKey` secret), `Data:Root` (resolved upward from the current dir, so
`dotnet run --project` from repo root finds `data/`). Never put keys in appsettings.

## Architecture

Layers, flows (ingest, a question, an attached PDF), the engines, caches, eval and the decisions behind them are in
[ARCHITECTURE.md](ARCHITECTURE.md); read it before a change that crosses projects. Experiment results are in `EVALS.md`. The reasons and rejected alternatives behind the
decisions are ADRs in [docs/adr](docs/adr/README.md); a change that reverses or replaces a recorded decision gets a new ADR that supersedes the old one
(skill `architecture-decision-records`). What to keep true when you edit:

**Layering.** References point inward: hosts (`Cli`, `Web`, `Mcp`) → `Infrastructure` → adapters (`Embeddings.*`, `Chat.Ollama`, `Rerank.Tei`) → `Core` → `Domain`.
- `Domain`: no package references, no IO, pure functions over immutable records. A rule that needs a file, a PDF or a model call does not belong here.
- `Core`: no cloud SDKs (Anthropic, Google, Qdrant), only local libraries (PdfPig, PDFtoImage, Markdig) and the ports `IEmbeddingGenerator`, `IDocStore`,
  `IReranker`, `IModelConversation`. Claude calls reach Core as delegates (`SpecExtractor`, `PinoutExtractor`, `DiagramDescriber` take completer funcs).
  A new cloud dependency: the interface or delegate in Core, the implementation in Infrastructure.
- An adapter references only Core. A new embedding provider is a new `Embeddings.<Name>` project, an `EmbeddingOptions` name and a case in `AddWingBuildHandbook`.
- The Claude loop is not behind `IChatClient`: `IModelConversation` is turn-level, so `AdvisorAgent` / `ChatSession` (grounding, retry, rollback, question
  limit, attachment note) stay provider-free.
- DI: everything is a singleton except `AdvisorTools` (scoped: per-conversation retrieved chunks and attached components); `AnthropicClient` is `Lazy<>`.

**Opt-in, not wired.** `Rerank.Tei`, hybrid search, semantic and small-to-big chunking, ruled-table reading (`Ingest/Tables`, `ingest --tables`), `ComponentRouter`, `QueryGlossary`, `PartNumberDetector` (`--mode auto`) and `SearchQuery.SparseText`
are reachable only from `search` / `eval-retrieval` / `ingest` flags and `AdvisorTools.RouteToNamedComponent` (the router as a filter; as a matcher it feeds the coverage hint, which is on). `search_docs` stays dense; wire one in only
after `EVALS.md` shows a gain, and put the run there either way. Contextual chunk headers (`Ingest/ChunkHeader`) are on.

**Ingest and catalog.**
- Folder name → catalog id (`ComponentIdNormalizer`); chunk ids are deterministic, so re-ingest is idempotent. Pass `--force-embed` after changing the
  embedding model or dimensions; a `ChunkHeader` change or a new `SparseEncoder.Version` re-embeds without a flag (the hash covers both, so one collection never mixes two sparse weight scales: bump the version when the stored sparse vector changes).
- Existing catalog JSON is never overwritten unless `--force-catalog`. `extract-pinouts --force` never replaces a `verified: true` pinout. A human checks a
  pinout against the datasheet before `verified` is set.
- Every catalog spec field is nullable; a rule treats null as Unknown, never as a failure.

**Deterministic engines** (`Domain/Compatibility`, `Domain/Wiring`).
- `CompatibilityChecker`: one verdict per rule, Pass / Fail / Unknown; an Unknown issue carries `MissingFields` (component id and catalog field). One null
  count (say, only `servoOutputs`) is Unknown, never Fail. Voltages and amps are formatted invariant.
- `BuildEstimator` and `data/guides/mission-presets.md`: `BuildEstimatorPhysicsTests` keeps the worked example in step with the code, change both together.
- `PropulsionSizer` and `data/guides/propulsion-sizing.md`: `PropulsionSizerTests` pins the worked example, change both together. The markdown tables from
  `PropulsionSizingRenderer` and the wiring table from `WiringPlanRenderer` are shown verbatim by the chat.

**Telemetry.** `Core/Telemetry` is the one `ActivitySource`; a new span goes through its helpers and carries names, counts, ids, scores and tokens only, never
prompts, answers, queries, tool arguments or document text. A span ends before the work it must not contain starts (the `chat` span before the tool calls). The exporter
(`AddWingBuildHandbookTelemetry`, Infrastructure) is opt-in via `OTEL_EXPORTER_OTLP_ENDPOINT`. See ARCHITECTURE.md, Telemetry.

**Agent tools.** Seven strict-schema tools in `ToolSchemas`, dispatched in `AdvisorTools`.
- Every property is required, optional ones are nullable. The API allows 16 nullable (union-typed) parameters over all strict tools together (a test counts
  them), so a newer numeric argument is a plain number with a stated "not given" value (0, or 15 °C for the temperature); `check_compatibility`'s `platform` is
  a plain enum with an `Unspecified` value.
- A tool failure returns `{"error": ...}` instead of throwing. `HttpRequestException` / `IOException` (Vertex, Qdrant; `QdrantDocStore` wraps gRPC errors in
  `IOException`) add `"unavailable": true`, and the system prompt tells the model to say the search is down rather than answer from memory.
- `search_docs` takes `query` in the user's words and `englishQuery`, which is what gets embedded. `SearchCoverage` adds a `coverage` hint to a result that misses a named
  part or a part number; the model decides whether to search again, the code never does (ADR-0039). Eval cases can list `searchedComponents`.
- `GroundingCheck`: an unresolved citation makes `AdvisorAgent` retry once (kept only if it ended normally with fewer unresolved citations); pads, numbers and
  ids only warn. A failed turn is rolled back so the history stays API-valid. `SystemPrompt` ends with the "Scope and untrusted content" block;
  `ChatSession.MaxQuestionLength` (4000) refuses longer questions before any call.
- A change to the prompt, tools or models means `eval --record` again.

**Attached PDF (web chat only).** The text of an attached file is untrusted at every step: limits (20 MB, 40 pages counted before any text is read, 12 vision
pages, `.pdf` only), `DocumentLoader.Load(..., visibleOnly: true)`, `UntrustedText.Clean` on free-text fields and on names in the attachment note
(`ChatSession.Clean`), `ExtractionCheck` clearing a voltage, current, weight or BEC rail the text never states (counts are not checked). Components live in
the scoped `AdvisorTools` overlay only and nothing is written to the catalog or Qdrant. `ExtractionCache` (`data/.cache/extraction/`) stores only a raw completion
that parsed; parsing, `ExtractionCheck` and id assignment run on every read. `PinoutExtractor` shares the cache; `extract-pinouts --force` passes `refresh` (asks the
model again, replaces the entry), and a completion with no usable pads is not cached. Not done: CLI `/attach`, an eval case with an attachment.

**Claude provider.** `ClaudeClientFactory` builds the same SDK client type for Vertex, the Anthropic API, Bedrock and Foundry; nothing else knows the platform.
A new platform is an enum value, a case in `Create` and a credentials resolver with tests. Model ids are the platform's own. The refusal fallback model
(`claude-opus-4-8`) exists on Vertex only; on Bedrock and Foundry it is off until `Claude:FallbackModel` is set. Not checked against a live Bedrock or Foundry
account: whether every beta feature the agent uses (strict tools, effort, top-level `cache_control`, structured outputs) is accepted there.

**Local model (`Chat.Ollama`).** A small model exercises the loop, strict arguments, grounding, retry and rollback with no key; it does not measure answer
quality, so never paste its `eval` numbers as a baseline. `--local --record` is refused (cassettes hold Claude's answers).

**Eval.** `eval/questions.jsonl`: `expectedFacts` are language-neutral tokens (pad names, file names), `forbiddenFacts` are tokens a made-up answer would
contain, `neg-*` cases must be refused. `eval --replay` plays a cassette back with no Claude call; `drift` means record the case again; it cannot change the
scorer's pass/fail, it guards the plumbing. `eval/retrieval.jsonl` (`RepoRetrievalSetTests` checks its shape): labelling rules, baselines and the
experiment log live in `EVALS.md`; paste a new baseline from `--report`, never by hand.

## Tests tied to repo data

`RepoCatalogTests` validates every file in `data/catalog/`; `RepoWiringTests` plans a real board from the verified
pinouts and asserts the pad names the wiring eval cases expect. Editing catalog JSON or the planner can break these
and the matching `eval/questions.jsonl` facts and README demo — update them together. `RepoTargetTests` checks the real
`matek-f405-wte` against the fetched iNav `MATEKF405TE` (skips when `data/targets/MATEKF405TE` is absent), so editing that file's
`servoOutputs`, S-pad notes or UART groups can break it. Unit tests use
`tests/.../TestData/catalog/` and fakes in `tests/.../Fakes/` (`FakeDocStore`, `FakeEmbeddingGenerator`,
`FakeHttpHandler`); Claude calls are injected as delegates (`Func<MessageCreateParams, ..., Task<BetaMessage>>`,
completer funcs for `SpecExtractor` / `PinoutExtractor` / `DiagramDescriber`), so tests stub them directly.

## Repo notes

- `data/**/*.pdf`, `data/.cache/`, `docs/` (except `docs/adr/`) are git-ignored; datasheet sources listed in `data/sources.md`.
- `data/targets/*/` (iNav `target.h` / `target.c`, GPL-3, fetched by `scripts/fetch-inav-targets.ps1`) is git-ignored; `check-targets` compares them with catalog pinouts, no model call.
- Out of scope: prices/availability, quadcopters / Betaflight, servo / ESC-signal / video wiring in the planner.
