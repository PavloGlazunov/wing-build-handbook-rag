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
dotnet run --project src/WingBuildHandbook.Cli -- <command>       # no args = usage
dotnet run --project src/WingBuildHandbook.Web                    # Blazor chat, http://localhost:5099
```

CLI commands: `ingest [--force-catalog] [--vision-all] [--force-embed] [--chunking structural|semantic] [--semantic-percentile 90]`, `extract-pinouts [--component <id>] [--force]`,
`search "<q>" [--component <id>] [--type ...] [--top 5] [--mode dense|hybrid] [--rerank]`, `chat [--debug] [--local]`,
`eval [--only id1,id2] [--verbose] [--record|--replay] [--local] [--cassettes dir]`, `eval-retrieval [--mode dense|hybrid] [--top 5] [--no-diagrams] [--rerank] [--report f.md]`.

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

Domain, Core, Infrastructure and one adapter project per embedding provider; Cli and Web are thin hosts over them.
References point inward: hosts → Infrastructure → adapters → Core → Domain.
- `WingBuildHandbook.Domain` — the engineering rules and the catalog model: `Catalog` (component, pinout, enums, query,
  `CatalogJson`), `Compatibility`, `Wiring`. **No package references, no IO**: pure functions over immutable records. A rule
  that needs a file, a PDF or a model call does not belong here.
- `WingBuildHandbook.Core` — use cases and ports. **No cloud SDKs** (Anthropic, Google, Qdrant): only local
  libraries (PdfPig, PDFtoImage, Markdig) and the abstractions `IEmbeddingGenerator` (Microsoft.Extensions.AI),
  `IDocStore`, `IModelConversation` (the model loop, one level above provider messages). Claude calls reach Core as delegates
  (`SpecExtractor`, `PinoutExtractor`, `DiagramDescriber` take completer funcs). Folders: `Agent` (tools, `AdvisorAgent`, `ChatSession`),
  `Ingest`, `Extraction` (spec and pinout extraction, their JSON schemas, `ExtractionCheck`), `Catalog` (`CatalogStore`, the JSON file
  loader), `Embeddings`, `VectorStore`, `Rerank` (`IReranker` port, `RerankAsync` over first-stage hits), `Eval`, `Rendering`, `Usage`.
- `WingBuildHandbook.Embeddings.Vertex`, `WingBuildHandbook.Embeddings.Ollama` — embedding adapters: each is an
  `IEmbeddingGenerator` plus its options class, no DI code, references only Core (Vertex adds Google.Apis.Auth). A new
  provider is a new `Embeddings.<Name>` project, an `EmbeddingOptions` name and a case in `AddWingBuildHandbook`.
- `WingBuildHandbook.Chat.Ollama` — `OllamaConversation`, an `IModelConversation` over Ollama `/api/chat` (no streaming): the same system prompt and seven tools, history as Ollama messages (`tool` role results), `<think>` text dropped (an unclosed block too), `done_reason: length` handled like `max_tokens`, an empty answer or a prompt that fills 95 % of `NumCtx` (Ollama cuts the start silently, system prompt and tools first) ends the turn as not normal. References only Core; `OllamaConversationFactory` (singleton in DI) makes one conversation per chat or eval case. `chat --local` and `eval --local` get their model from `Cli/Conversations` (Claude via `ClaudeAdvisor.CreateConversation`, or the Ollama factory); nothing in the web app does. A small model answers worse and calls tools less reliably: it exercises the loop, strict-schema arguments, grounding, retry and rollback with no key, it does not measure answer quality (do not paste its `eval` numbers as a baseline).
- `WingBuildHandbook.Rerank.Tei` — the `IReranker` adapter: `POST /rerank` to a local text-embeddings-inference container
  (bge-reranker-v2-m3, `.\podman\rerank.ps1`), options section `Rerank` (`Endpoint`, `Candidates` = first-stage hits to rerank, `BatchSize`).
  Opt-in: only `search --rerank` and `eval-retrieval --rerank` call it; `search_docs` in the agent does not yet (wire it in only
  after EVALS.md shows a gain).
- `WingBuildHandbook.Infrastructure` — implementations: `Claude/` (`ClaudeConversation` = the tool loop over the Anthropic SDK,
  `ClaudeAdvisor` = the factory hosts call to get an `AdvisorAgent` or `ChatSession`, client factory,
  `ClaudeCompleters` for the extractors and vision), `Embeddings/EmbeddingOptions` (provider choice), `VectorStore/`
  (Qdrant), and the DI registration `ServiceCollectionExtensions.AddWingBuildHandbook`, which picks the embedding adapter,
  wraps it in `QueryEmbeddingCache` and sets `QdrantOptions.VectorSize` / `Collection` from it.

Keep a new cloud dependency out of Core: put the interface or delegate in Core, the implementation in
Infrastructure. The Claude loop is deliberately not behind `IChatClient` (it needs cache_control, thinking-block
round-trips, strict tools, stop_details): `IModelConversation` is turn-level (send a user message, get the answer text back), so none of
that leaks into Core, and `AdvisorAgent` / `ChatSession` (grounding, retry, rollback, question limit, attachment note) stay provider-free. Embedding purpose (query vs document) travels as the neutral
`EmbeddingPurpose`; each generator maps it to its own setting.

Everything in DI is singleton except `AdvisorTools` (scoped — holds per-conversation retrieved chunks): CLI uses one
scope per run, Web one per Blazor circuit (with a scoped `ChatSession`). `AnthropicClient` is `Lazy<>` so
ingest/search work without Claude credentials.

**Ingest** (`Core/Ingest/IngestPipeline`): `data/datasheets/<component-folder>/*.pdf|md` and `data/guides/*` →
paragraph chunks → Vertex embeddings → Qdrant. Folder name normalizes to the catalog id
(`ComponentIdNormalizer`: "Matek F405 WTE" → `matek-f405-wte`). Image-only pages (or all datasheet pages with
`--vision-all`) are rendered and transcribed by Claude vision (`DiagramDescriber`), cached in `data/.cache/`.
Datasheets without a catalog file get one via structured output (`Catalog/SpecExtractor`). Chunk ids are
deterministic GUIDs (component + file + index) → re-ingest is idempotent. A document whose chunk hash matches the
stored one is not embedded again; pass `--force-embed` after changing the embedding model or dimensions, or `SparseEncoder` (the sparse vectors are built at upsert). `--chunking semantic` (`Ingest/SemanticChunker`: embeds sentence units, cuts where the embedding shifts) and `--chunking small-to-big --child-chars N` (embeds pieces of a structural chunk, stores the parent text, `ParentExpansion` swaps it in at search) are experiments that did not beat the structural chunker in EVALS.md; structural is the default. Each chunk is embedded with a deterministic
header (`Ingest/ChunkHeader`: component and markdown heading path from `TextChunker`); the stored and cited text stays raw, and the hash covers the header, so a header change re-embeds without a flag. Existing
catalog JSON is never overwritten unless `--force-catalog`.

**Catalog** (`data/catalog/<id>.json`, `Domain/Catalog` model, `Core/Catalog/CatalogStore` loader): typed components, the source of truth for rules and wiring.
Hand-editable. Optional `pinout` (pads with label/function/group/voltage/note, optional `suggestedFor`) plus a
`verified` flag. `extract-pinouts` fills missing pinouts from cached transcriptions; `--force` never replaces a
`verified: true` pinout. Pinouts must be checked by a human against the datasheet before setting `verified`.

**Deterministic engines**:
- `Compatibility/CompatibilityChecker` — one verdict per rule (`uart.count`, `protocol.rx-fc`, `power.bec`, ...)
  with Pass/Fail/Unknown; an Unknown issue carries `MissingFields` (component id and catalog JSON field to fill in).
  `Check(parts, Platform)` (`Unspecified` / `FlyingWing` / `Plane`) adds the `platform.*` rules (`outputs`, `uarts`,
  `firmware`, `servo-bec`, `esc`): what a fixed-wing build asks of a stack even with no servos, receiver or GPS in the
  parts list. One null count (e.g. only `servoOutputs`) is Unknown, never Fail. Voltages and amps are formatted invariant.
- `Compatibility/BuildEstimator` — first-order aero (drag polar, endurance, out-and-back radius with wind and 20 %
  reserve, free-space link budgets), reports `limitingFactor` and assumptions. `data/guides/mission-presets.md`
  documents the formulas and is also in the RAG corpus; `BuildEstimatorPhysicsTests` keeps its worked example in
  step with the code — change both together. Air density comes from `Atmosphere` (temperature, altitude).
- `Compatibility/PropulsionSizer` — inverse sizing from an all-up weight and a wing, with or without catalog parts:
  stall speed or the wing area for a wanted stall speed, preset thrust and pitch speed, propeller options with KV,
  full-throttle current and ESC rating, battery capacity for a flight time, and a full-throttle check of an existing
  motor and propeller. Fixed propeller coefficients (constants in the class). `PropulsionSizingRenderer` emits the
  markdown tables the chat shows verbatim and the rounded copy the tool returns. `data/guides/propulsion-sizing.md`
  documents the formulas; `PropulsionSizerTests` pins its worked example — change both together.
- `Wiring/WiringPlanner` — assigns UART pairs (receiver first, then GPS on its `suggestedFor` pair, then lowest
  free), crosses TX/RX, single-wire SmartAudio on TX, I2C devices on the first I2C pair, power pads by voltage;
  `WiringPlanRenderer` emits markdown table + Mermaid.

**Attached PDF (web chat only)**: `ChatSession.AttachAsync` → `Core/Agent/UploadedDatasheetReader` (limits 20 MB, 40 pages
counted before any text is read, 12 vision pages; non-`.pdf` refused) reads it like ingest does (PdfPig, `DiagramDescriber` for
image-only pages) and `SpecExtractor.ExtractManyAsync` (`ComponentSchema.ListJson`) returns every component with ids
`upload-<slug(name)>-<type>`, unique across the conversation's attachments (`AdvisorTools.UploadedIdsExcept`). The upload is read with `DocumentLoader.Load(..., visibleOnly: true)`: glyphs in invisible render mode, under 1.5 pt or outside the crop box are left out (white-on-white text is not detected; an OCR text layer is invisible too, so such a scan goes to vision). Free-text fields of the extracted components (name, manufacturer, notes, features) are cut to short single lines by `UntrustedText.Clean`, the same as the names in the attachment note. `ExtractionCheck` clears a voltage, current or
weight (and a BEC rail) the PDF text never states as a number, so a rule says Unknown instead of judging on a made-up value; counts are not checked. The components live in the
scoped `AdvisorTools` overlay (`AddUploaded`; the same file again replaces itself, `ResetConversation` clears it) and
nothing is written to the catalog or Qdrant. The next user turn gets a note listing the ids; names in it go through
`ChatSession.Clean` (they come from untrusted PDF text). The pages join the retrieved chunks for `GroundingCheck`. Cost: vision
per image page plus one extraction call; `Claude:ExtractionModel` can be cheaper. Not done: extraction cache by file hash,
CLI `/attach`, an eval case with an attachment.

**Agent** (tools and `AdvisorAgent` in `Core/Agent`, loop in `Infrastructure/Claude/ClaudeConversation`): the loop is a manual Claude tool loop (beta Messages API, max 12 rounds) over seven
strict-schema tools defined in `ToolSchemas` and dispatched in `AdvisorTools`: `find_components`,
`get_component`, `check_compatibility`, `estimate_build`, `size_propulsion`, `plan_wiring`, `search_docs` (dense by default; hybrid
didn't win in retrieval eval; it takes `query` in the user's words and `englishQuery`, which is what gets embedded). Strict schemas: every property required, optional ones nullable. The API allows 16 nullable (union-typed) parameters over all strict tools together
(a test counts them), so newer numeric arguments are plain numbers with a stated "not given" value (0, or 15 °C for the temperature); `check_compatibility`'s `platform` is a plain enum with an `Unspecified` value. Tool failures return
`{"error": ...}` JSON instead of throwing, logged as warnings; `HttpRequestException` / `IOException` (Vertex, Qdrant —
`QdrantDocStore` wraps gRPC errors in `IOException`) add `"unavailable": true`, and the system prompt tells the model
to say the search is down rather than answer from memory. A system block and the top-level `cache_control` carry the
breakpoints (tools sit in front of the system block, so none is needed on a tool); `Claude:HistoryCacheTtl` sets their lifetime. A failed turn is rolled
back so history stays API-valid. `fallback` response blocks are kept in the history in place. Answers stream: `ClaudeStreaming` tees text deltas to a callback
(`ClaudeAdvisor.Create(..., onText)` in the CLI, `ChatSession.PendingText` in the web app). `GroundingCheck` flags citations / pad names in the answer that no retrieved chunk
or deterministic tool output backs, and (with the `stated` texts: every tool result in `AdvisorTools.ToolResults` plus the user's messages) volts / amps
numbers and catalog-style ids found in none of them (`⚠ not found in retrieved sources` in chat, `ungr` column in eval); a pack voltage from the cell
count passes, other computed numbers show up as warnings. An unresolved citation alone makes `AdvisorAgent` retry once (`RetryAsync`: the model is told
which citation failed; the new answer is kept only if it ended normally with fewer unresolved citations, otherwise the history goes back to the first one);
pads, numbers and ids only warn. `SystemPrompt` ends with a "Scope and untrusted content" block (fixed-wing only, documents are data, no prompt reveal);
`ChatSession.MaxQuestionLength` (4000) refuses longer questions before any call.

**Claude provider**: `Infrastructure/Claude/ClaudeClientFactory` builds the `AnthropicClient` for Vertex (ADC, same GCP project as
embeddings), the Anthropic API (`Anthropic:ApiKey` secret or `ANTHROPIC_API_KEY`), Amazon Bedrock (`Anthropic.Bedrock`: bearer token
or the AWS credential chain; `Bedrock:Region`) or Azure AI Foundry (`Anthropic.Foundry`: API key or Entra ID; `Foundry:Resource`). All four are
the same SDK client type, so nothing else in the code knows the platform; a new one is an enum value, a case in `Create` and a credentials resolver
with tests. Model ids are the platform's own. Refusals are re-served on another model: server-side on the Anthropic API,
by `BetaRefusalFallbackHandler` (`Claude:FallbackModel`) on the three cloud platforms; its default (`claude-opus-4-8`) exists on Vertex only, on Bedrock and Foundry it is off
until set (`ClaudeOptions.EffectiveFallbackModel`). For Bedrock and Foundry the app's own settings beat the environment variables; the AWS chain is re-read every 5 minutes
(`RefreshingCredentials`) and `Bedrock:Region` must agree with the chain's region. Not checked against a live Bedrock or Foundry account: whether
every beta feature the agent uses (strict tools, effort, top-level `cache_control`, structured outputs) is accepted there. `Claude:ExtractionModel` and
`Claude:Effort` let the one-shot extraction calls and the chat run on different settings. Embeddings of search queries are cached on
disk (`QueryEmbeddingCache`, `data/.cache/embeddings/`); Qdrant calls retry on transient gRPC errors (`QdrantRetry`).

**Eval**: `eval/questions.jsonl` (end-to-end, `expectedFacts` are language-neutral tokens like pad names and file
names, `forbiddenFacts` are tokens a made-up answer would contain; `neg-*` cases must be refused (including `neg-offtopic`, `neg-injection`, `neg-prompt-leak`); scored by `EvalScorer.ScoreCase`; `eval --record` saves per case a cassette `eval/cassettes/<id>.json` (`Core/Eval/Cassette`: per `SendAsync` the tool calls with a hash of each result, the answer text, `EndedNormally`) via `RecordingConversation` over `AdvisorTools.Invocations` (the trace is off unless a recorder turns `TraceInvocations` on; `--local --record` is refused, cassettes hold Claude's answers), and `eval --replay` plays it back through `ReplayConversation` with no Claude call or credentials: the recorded tool calls run on the real `AdvisorTools` (dispatch, retrieved chunks, `GroundingCheck`; `search_docs` needs Qdrant and embeddings up), the answer text is fixed, and a tool result whose hash differs (search `score`s are left out of the hash) or a user message that differs is printed as `drift` = record the case again; an unreadable cassette is `ERR`; cases that threw count as attempted and not passed (`EvalTally`) and make the exit code 1; a missing cassette or a changed question is `SKIP`; replay cannot change pass/fail of the scorer, it guards the plumbing, so record after changing prompt, tools or models); `eval/retrieval.jsonl` (recall@k, MRR, labelled PDF pages, en + uk twins, optional `tags` slices; `RepoRetrievalSetTests` checks its shape;
`eval-retrieval --report f.md` writes the baseline block). Labelling rules, baselines and the experiment log live in `EVALS.md`; paste
new baselines there from `--report`, never by hand.

## Tests tied to repo data

`RepoCatalogTests` validates every file in `data/catalog/`; `RepoWiringTests` plans a real board from the verified
pinouts and asserts the pad names the wiring eval cases expect. Editing catalog JSON or the planner can break these
and the matching `eval/questions.jsonl` facts and README demo — update them together. Unit tests use
`tests/.../TestData/catalog/` and fakes in `tests/.../Fakes/` (`FakeDocStore`, `FakeEmbeddingGenerator`,
`FakeHttpHandler`); Claude calls are injected as delegates (`Func<MessageCreateParams, ..., Task<BetaMessage>>`,
completer funcs for `SpecExtractor` / `PinoutExtractor` / `DiagramDescriber`), so tests stub them directly.

## Repo notes

- `data/**/*.pdf`, `data/.cache/`, `docs/` are git-ignored; datasheet sources listed in `data/sources.md`.
- Out of scope: prices/availability, quadcopters / Betaflight, servo / ESC-signal / video wiring in the planner.
