# Architecture

A RAG assistant for fixed-wing FPV builds (iNav / ArduPlane): component selection, compatibility, pinouts and wiring.
The design rule is that code decides and the LLM explains and cites. Compatibility rules, the build estimator, the propulsion
sizer and the wiring planner are deterministic C# with tests; Claude calls them as tools and phrases the answer. New
engineering logic goes into that code, not into the system prompt.

This file describes how the parts fit together. `CLAUDE.md` keeps only the rules an agent must follow when changing the code and
points here for the rest. `EVALS.md` holds the measurements behind the retrieval decisions (see [docs/adr](docs/adr/README.md)).

## Layers

References point inward. Neither a host nor Core ever sees a cloud SDK type.

```mermaid
flowchart TD
    subgraph Hosts
        Cli[Cli<br/>commands, chat REPL]
        Web[Web<br/>Blazor chat, PDF attach]
        Mcp[Mcp<br/>stdio MCP server]
    end
    Infra[Infrastructure<br/>Claude loop, Qdrant store, DI registration]
    subgraph Adapters
        EV[Embeddings.Vertex]
        EO[Embeddings.Ollama]
        CO[Chat.Ollama]
        RT[Rerank.Tei]
    end
    Core[Core<br/>use cases and ports]
    Domain[Domain<br/>catalog model, rules, wiring<br/>no packages, no IO]

    Cli --> Infra
    Web --> Infra
    Mcp --> Infra
    Infra --> EV
    Infra --> EO
    Infra --> CO
    Infra --> RT
    Infra --> Core
    EV --> Core
    EO --> Core
    CO --> Core
    RT --> Core
    Core --> Domain
```

| Project | Holds | May not |
|---|---|---|
| `Domain` | `Catalog` (component, pinout, enums, query, `CatalogJson`), `Compatibility`, `Wiring`, `Targets` (parser of an iNav `target.h` / `target.c` and the pinout cross-check): pure functions over immutable records | reference a package, touch a file, a PDF or a model |
| `Core` | use cases and ports: `Agent`, `Ingest`, `Extraction`, `Catalog` (`CatalogStore`), `Embeddings`, `VectorStore`, `Rerank`, `Eval`, `Rendering`, `Usage`; local libraries only (PdfPig, PDFtoImage, Markdig) and the abstractions `IEmbeddingGenerator`, `IDocStore`, `IReranker`, `IModelConversation` | reference Anthropic, Google or Qdrant |
| `Embeddings.Vertex`, `Embeddings.Ollama` | one `IEmbeddingGenerator` and its options class each; no DI code | reference anything but Core (Vertex adds Google.Apis.Auth) |
| `Chat.Ollama` | `OllamaConversation`, an `IModelConversation` over Ollama `/api/chat` | reference anything but Core |
| `Rerank.Tei` | the `IReranker` adapter for a local text-embeddings-inference container | reference anything but Core |
| `Infrastructure` | `Claude/` (tool loop, advisor factory, completers), `VectorStore/` (Qdrant), `Embeddings/EmbeddingOptions`, the DI registration `AddWingBuildHandbook`, the OpenTelemetry exporter `AddWingBuildHandbookTelemetry` | be referenced by Core or an adapter |
| `Cli`, `Web` | thin hosts: argument parsing, rendering, a Blazor circuit | hold logic |
| `Mcp` | thin host: the seven `ToolSchemas` tools as an MCP server over stdio; list = `ToolSchemas.All`, call = `AdvisorTools.DispatchAsync` in a fresh scope per call (no conversation, nothing accumulates); a tool failure (building `AdvisorTools` included) is a result with `isError`; it refuses to start when `Data:Root` has no catalog files; `search_docs` carries an untrusted-content note in its description; stdout is the protocol, logs go to stderr; defaults to `Embeddings:Provider` = `Ollama` | hold logic, redefine a tool schema, call Claude |

Dependency lifetimes: everything in DI is a singleton except `AdvisorTools` (scoped: it holds the chunks retrieved in one
conversation and the components attached to it). The CLI uses one scope per run, the web app one per Blazor circuit, the MCP server one per tool call, with a
scoped `ChatSession`. `AnthropicClient` is `Lazy<>`, so `ingest` and `search` run without Claude credentials.

`AddWingBuildHandbook` picks the embedding adapter, wraps it in `QueryEmbeddingCache`, and sets `QdrantOptions.VectorSize` and `Collection` from
it (the vector size is not configured by hand). The embedding purpose (query or document) travels as the neutral `EmbeddingPurpose`; each
generator maps it to its own setting.

### Adapters in detail

- `Chat.Ollama`: `OllamaConversation` talks to `/api/chat` without streaming, with the same system prompt and seven tools; history is Ollama
  messages (results in the `tool` role). `<think>` text is dropped (an unclosed block too), `done_reason: length` is handled like `max_tokens`, and an
  empty answer, or a prompt that fills 95 % of `NumCtx` (Ollama cuts the start silently, system prompt and tools first), ends the turn as not normal.
  `OllamaConversationFactory` (a singleton) makes one conversation per chat or eval case. `chat --local` and `eval --local` take their model from
  `Cli/Conversations` (Claude through `ClaudeAdvisor.CreateConversation`, or this factory); nothing in the web app does. A small model answers worse
  and calls tools less reliably. It exercises the loop, strict arguments, grounding, retry and rollback with no key, but it does not measure answer
  quality, so its `eval` numbers are not a baseline.
- `Rerank.Tei`: `POST /rerank` to a text-embeddings-inference container (bge-reranker-v2-m3, `.\podman\rerank.ps1`). Options section `Rerank`:
  `Endpoint`, `Candidates` (first-stage hits to rerank), `BatchSize`. `RerankAsync` reorders first-stage hits; `CachedReranker` remembers the scores.
- `Embeddings.Vertex` (`gemini-embedding-001`, 768 dims) and `Embeddings.Ollama` (`bge-m3`, 1024 dims, its own collection; `Dimensions` is
  checked on every response).

## Ingest

```mermaid
flowchart LR
    Files["data/datasheets/&lt;component&gt;/*.pdf|md<br/>data/guides/*"] --> Load[DocumentLoader<br/>PdfPig text]
    Load --> Img{image-only page?}
    Img -- yes --> Vision[DiagramDescriber<br/>Claude vision, cached by file hash]
    Img -- no --> Chunk
    Vision --> Chunk[TextChunker<br/>paragraphs, 3200 / 400 chars]
    Chunk --> Header[ChunkHeader<br/>component + heading path]
    Header --> Emb[IEmbeddingGenerator<br/>Vertex or Ollama]
    Emb --> Qdrant[(Qdrant<br/>dense + sparse vectors)]
    Files -. no catalog entry yet .-> Spec[SpecExtractor<br/>structured output, cached]
    Spec -.-> Cat[(data/catalog/*.json)]
```

- Image-only pages (or every datasheet page with `--vision-all`) are rendered and transcribed by `DiagramDescriber`.
- `ingest --tables` (opt-in, [ADR-0038](docs/adr/0038-pdf-tables-lattice.md)) reads tables drawn with borders as markdown pipe-tables before chunking. `Ingest/Tables`: `PdfRulings` (the
  PdfPig adapter) → `LatticeDetector` (lines and words as plain numbers: grid, merged cells, rows; a box less than 60 % filled is a drawing) → `MarkdownTable`;
  `TextChunker` cuts a long table by rows and repeats the header. Text outside the tables keeps the content-stream order.
- The folder name becomes the catalog id (`ComponentIdNormalizer`: "Matek F405 WTE" → `matek-f405-wte`).
- Chunk ids are deterministic GUIDs (component + file + index), so re-ingest is idempotent. A document whose content hash matches
  the stored one is not embedded again; `--force-embed` is for a changed embedding model or its dimensions (a new `SparseEncoder.Version` is part of the hash and rebuilds every document by itself).
- Each chunk is embedded with a deterministic header (`ChunkHeader`); the stored and cited text stays raw, and the hash covers the
  header, so a header change re-embeds without a flag.
- Sparse vectors are built at upsert (`SparseEncoder.EncodeDocument`: BM25 term weight with length normalization, whole identifiers
  such as `SAM-M10Q-00B` as one term; Qdrant applies IDF). A query is encoded with raw term counts (`Encode`), so dot product times IDF
  is the BM25 score. Stemming and stop words are left out on purpose: identifiers must match as written.
- Semantic chunking and small-to-big chunking exist behind flags; neither beat the structural chunker (see `EVALS.md`).
- Existing catalog JSON is never overwritten without `--force-catalog`.

## Catalog

`data/catalog/<id>.json` is the typed source of truth for rules and wiring, hand-editable. Every spec field is nullable (datasheets
are incomplete) and a rule treats null as *Unknown*, never as a failure. An optional `pinout` lists pads (label, function, group,
voltage, note, optional `suggestedFor`) with a `verified` flag. `extract-pinouts` fills missing pinouts from cached vision
transcriptions; `--force` never replaces a `verified: true` pinout. A human checks a pinout against the datasheet before setting
`verified`: the web app's `/review` page (Development environment only) shows the pads next to the datasheet page (rendered PDF page, plus the
vision transcription from `data/.cache/` that the extractor read) and writes `pinout.verified` into the catalog file. Logic is `Core/Extraction/PinoutReviewer`
(thin Razor page over it): it reads the catalog file itself, never calls a model, looks PDFs up among the component's own documents (the request never
names a path), and refuses a verify when the pads changed since the page loaded (a version hash of the pads). The write keeps the file byte for byte
apart from the flag (`PinoutReviewerTests` checks every repo catalog file). The running chat holds the catalog loaded at start-up, so it sees the flag after a restart.

A pinout can also be cross-checked against iNav's own definition of the board ([ADR-0037](docs/adr/0037-inav-target-cross-check.md)).
`check-targets [--component <id>]` reads `data/targets/targets.json` (the pinned iNav tag and the catalog id to target name map) and the
git-ignored `data/targets/<TARGET>/target.h` and `target.c` (GPL-3, downloaded by `scripts/fetch-inav-targets.ps1`). `Domain/Targets` parses them
(`TargetParser`) and `TargetCrossCheck` returns one Match / Mismatch / Unknown finding per check: `uart.count`, `uart.pads`, `i2c.buses`, `pwm.timers`
(each `Sn` pad's `TIMx_CHy` note against the target's timer entry) and `pwm.count` (the number of `Sn` pads against the number of `Sn`-labelled
outputs; the catalog `servoOutputs` and iNav's `MAX_PWM_OUTPUT_PORTS` are quoted as information and never change the verdict). A null catalog field is Unknown, `#if` variants are a union (the
report says so), and the command exits 1 on a Mismatch or a component it cannot check. It calls no model and no network, and it writes nothing: a person
still decides what to change and sets `verified`.

## Deterministic engines

| Engine | What it does |
|---|---|
| `Compatibility/CompatibilityChecker` | One verdict per rule (`uart.count`, `protocol.rx-fc`, `power.bec`, ...): Pass, Fail or Unknown. An Unknown issue names the component and the catalog field to fill in. `Check(parts, Platform)` (`Unspecified`, `FlyingWing`, `Plane`) adds the `platform.*` rules (`outputs`, `uarts`, `firmware`, `servo-bec`, `esc`): what a fixed-wing build asks of a stack even with no servos, receiver or GPS in the parts list. One null count (say, only `servoOutputs`) is Unknown, never Fail. Voltages and amps are formatted invariant. |
| `Compatibility/BuildEstimator` | First-order aero: drag polar, endurance, out-and-back radius with wind and a 20 % reserve, free-space link budgets. Reports the limiting factor and its assumptions. Air density from `Atmosphere`. |
| `Compatibility/PropulsionSizer` | Inverse sizing from an all-up weight and a wing: stall speed or the wing area for one, thrust, propeller options with KV and current, battery capacity for a flight time, a full-throttle check of an existing motor. `PropulsionSizingRenderer` emits the markdown tables the chat shows verbatim. |
| `Wiring/WiringPlanner` | Assigns UART pairs (receiver first, then GPS on its `suggestedFor` pair, then the lowest free), crosses TX/RX, puts SmartAudio on TX, I2C devices on the first I2C pair, power pads by voltage. `WiringPlanRenderer` emits a table and a Mermaid diagram. |

The formulas are written down in `data/guides/mission-presets.md` and `data/guides/propulsion-sizing.md`, which are also in the RAG
corpus; their worked examples are pinned by tests, so the guide and the code change together.

## Answering a question

```mermaid
sequenceDiagram
    actor U as User
    participant S as ChatSession
    participant A as AdvisorAgent
    participant M as IModelConversation
    participant T as AdvisorTools
    participant D as IDocStore + embeddings

    U->>S: question (Ukrainian)
    S->>A: ask, with the attachment note if any
    A->>M: SendAsync
    loop up to 12 rounds
        M->>T: tool call (strict schema)
        T->>D: search_docs only
        T-->>M: compact JSON, errors as {"error": ...}
    end
    M-->>A: answer text (streamed to the host)
    A->>A: GroundingCheck against retrieved chunks and tool results
    alt a citation resolves to nothing
        A->>M: retry once, naming the citation
    end
    A-->>S: answer + warnings
    S-->>U: rendered answer
```

- `IModelConversation` is turn-level: send a user message, get the answer text back. The Claude implementation
  (`Infrastructure/Claude/ClaudeConversation`) is a manual tool loop over the beta Messages API; `Chat.Ollama` is the local one.
- Seven strict-schema tools, defined in `ToolSchemas` and dispatched in `AdvisorTools`: `find_components`, `get_component`,
  `check_compatibility`, `estimate_build`, `size_propulsion`, `plan_wiring`, `search_docs`.
- `search_docs` is dense by default. It takes `query` in the user's words and `englishQuery`, which is what gets embedded (the corpus is English).
- A question about several parts is answered from one `search_docs` call per part with its `componentId`, issued together; that is a rule in the system prompt,
  and eval cases can require it (`searchedComponents`). `Agent/SearchCoverage` checks each non-empty result: a part the question names (`ComponentRouter.NamedIds`)
  with no result, or a part number (`PartNumberDetector.Identifiers`) in no chunk, adds a `coverage` object with a hint. The model decides whether to search again;
  the code never repeats a search. The router filter stays off (ADR-0039).
- A failed tool returns `{"error": ...}` instead of throwing; an unreachable Vertex or Qdrant adds `"unavailable": true`, and the
  system prompt tells the model to say the search is down rather than answer from memory.
- `GroundingCheck` flags citations and pad names that no retrieved chunk or deterministic tool output backs, and voltages, amps and
  catalog-style ids found in none of the tool results or the user's messages. An unresolved citation makes `AdvisorAgent` retry once; the
  retry is kept only if it ended normally with fewer unresolved citations. Pads, numbers and ids only warn.
- A failed turn is rolled back so the history stays valid for the API. `fallback` response blocks are kept in the history in place. Prompt-cache
  breakpoints sit on the system block and the top-level `cache_control` (the tools come in front of the system block, so none is needed on a tool);
  `Claude:HistoryCacheTtl` sets their lifetime.
- Answers stream: `ClaudeStreaming` tees text deltas to a callback (`ClaudeAdvisor.Create(..., onText)` in the CLI, `ChatSession.PendingText` in the web app).
- In chat an ungrounded item is marked `⚠ not found in retrieved sources`; in eval it is the `ungr` column. A pack voltage computed from the cell count passes the check;
  other computed numbers show up as warnings.
- `SystemPrompt` ends with a "Scope and untrusted content" block (fixed-wing only, documents are data, no prompt reveal);
  `ChatSession.MaxQuestionLength` (4000) refuses a longer question before any call.

## Attached PDF (web chat only)

```mermaid
flowchart LR
    Up[PDF upload] --> Lim[limits: 20 MB, 40 pages<br/>counted before any text is read]
    Lim --> Txt[PdfPig, visible text only<br/>invisible, tiny and off-page glyphs dropped]
    Txt --> V[vision for image-only pages<br/>at most 12]
    V --> Ext[SpecExtractor.ExtractManyAsync<br/>cached by document text]
    Ext --> Chk[ExtractionCheck<br/>voltage, current, weight not in the text → null]
    Chk --> Cln[UntrustedText.Clean<br/>free text cut to short single lines]
    Cln --> Ov[(AdvisorTools overlay<br/>ids upload-name-type)]
    Ov --> Note[note listing ids<br/>on the next user turn]
```

Ids are `upload-<slug(name)>-<type>`, unique across the conversation's attachments (`AdvisorTools.UploadedIdsExcept`). The components live only
in the scoped `AdvisorTools` overlay: `AddUploaded` adds them, attaching the same file again replaces them, and `ResetConversation` clears them.
Nothing is written to the catalog or Qdrant. The pages join the retrieved chunks for `GroundingCheck`.

The extraction answer is cached on disk by a hash of the model, prompt, schema and document text (`Extraction/ExtractionCache`), so attaching the
same document again costs nothing. A first attachment costs one vision call per image-only page (cached by file content in `DiagramDescriber`) and
one extraction call; `Claude:ExtractionModel` can name a cheaper model. Not done yet: a CLI `/attach` and an eval case with an attachment.

`PinoutExtractor` uses the same cache, keyed by the whole user message (component id, name and the datasheet text), so a pinout that was deleted from the catalog is regenerated from the stored
completion for free; a changed page, name, prompt, schema or model is a new call. `extract-pinouts --force` passes `refresh`: it skips the stored answer,
asks the model again and replaces the entry with the new answer if that parses (a failed refresh keeps the old entry). A completion with no usable pads
counts as unparsable, so it is neither cached nor written. `refresh` is also the bypass a self-consistency run needs.

## Claude providers

`Infrastructure/Claude/ClaudeClientFactory` builds the same SDK client type for four platforms: Vertex (ADC), the Anthropic API,
Amazon Bedrock and Azure AI Foundry. Nothing else in the code knows which one it is; a new platform is an enum value, a case in
`Create` and a credentials resolver with tests. Model ids are the platform's own. A refusal is re-served on another model:
server-side on the Anthropic API, by `BetaRefusalFallbackHandler` (`Claude:FallbackModel`) on the three cloud platforms.
`Claude:ExtractionModel` and `Claude:Effort` let the one-shot extraction calls and the chat run on different settings.

- Credentials: Vertex uses ADC and the same GCP project as the embeddings; the Anthropic API takes `Anthropic:ApiKey` (secret) or `ANTHROPIC_API_KEY`;
  Bedrock (`Anthropic.Bedrock`) a bearer token or the AWS credential chain, with `Bedrock:Region`; Foundry (`Anthropic.Foundry`) an API key or Entra ID, with
  `Foundry:Resource`. For Bedrock and Foundry the app's own settings beat the environment variables; the AWS chain is re-read every 5 minutes
  (`RefreshingCredentials`) and `Bedrock:Region` must agree with the chain's region.
- The default fallback model (`claude-opus-4-8`) exists on Vertex only; on Bedrock and Foundry the fallback is off until `Claude:FallbackModel` is set
  (`ClaudeOptions.EffectiveFallbackModel`).
- No live Bedrock or Foundry account has been used to check that every beta feature the agent uses (strict tools, effort, top-level `cache_control`,
  structured outputs) is accepted there.
- Qdrant calls retry on transient gRPC errors (`QdrantRetry`); `QdrantDocStore` wraps gRPC errors in `IOException`, which is how the tools tell "unavailable" from a bad argument.

## Telemetry

OpenTelemetry, off until `OTEL_EXPORTER_OTLP_ENDPOINT` is set (environment variable or configuration), so a run without a collector logs no
export errors. `.\podman\aspire.ps1` starts the Aspire dashboard (UI `http://localhost:18888`, OTLP/gRPC `localhost:4317`); then
`$env:OTEL_EXPORTER_OTLP_ENDPOINT = "http://localhost:4317"` in the shell that runs the CLI or the web app.

`Core/Telemetry` holds the one `ActivitySource` (`WingBuildHandbook`). `ActivitySource` is part of the runtime, so Core takes no package, and
a span costs nothing while no host listens. Span names and attributes follow the GenAI conventions:

| Span | Where | Attributes |
|---|---|---|
| `invoke_agent` | `AdvisorAgent.AskAsync`, one per question | tokens of the whole turn, `fpv.turn.rounds`, `fpv.turn.retried`, `fpv.grounding.*` counts |
| `chat {model}` | `ClaudeConversation`, `OllamaConversation`, one per request | `gen_ai.provider.name`, `gen_ai.request.model`, tokens (cache read and write apart), finish reason |
| `execute_tool {name}` | `AdvisorTools.DispatchAsync` | `gen_ai.tool.name`; status Error when the result is `{"error": ...}`; `fpv.tool.unavailable` |
| `retrieval` | `search_docs`, under its tool span | `gen_ai.request.top_k`, doc type, component id (given or routed), hit count, `fpv.search.hit_ids` (`source#chunkIndex`), `fpv.search.hit_scores` |
| `embeddings {model}` | `EmbeddingExtensions` (query and document embedding, so also ingest), under `retrieval` for a search | `gen_ai.provider.name`, `gen_ai.request.model` (both from the generator's `EmbeddingGeneratorMetadata`), `fpv.embed.count` |
| `rerank` | `RerankerExtensions.RerankAsync` | `fpv.rerank.candidates` |

A `chat` span ends before the tool calls it asked for start, so the tools are siblings of the requests, not children. Prompts, answers, queries,
tool arguments and document text are never recorded, only names, counts, ids, scores and tokens. The HTTP client instrumentation adds the calls to
Ollama, Vertex, the reranker and Qdrant (gRPC) under these spans; runtime and HTTP client metrics and the `ILogger` output go over the same endpoint.
The CLI never starts its host, so `StartWingBuildHandbookTelemetry` creates the providers and disposing the host flushes them.

Metrics come from the `WingBuildHandbook` meter (`Telemetry`, a runtime `Meter`, listed by `AddMeter`): `gen_ai.client.operation.duration` (seconds; operation
`chat` or `embeddings`, provider, model, `error.type` on failure) and `gen_ai.client.token.usage` (`gen_ai.token.type` = `input`, `output`, `cache_read`,
`cache_write`; zero counts are skipped; as on the spans, `input` is the uncached part, so the cache types are an extension of the convention, not part of it).
Tags are operation, provider and model only, never ids or text.
Not done, on purpose: an ASP.NET Core instrumentation for the web app (a Blazor circuit is mostly SignalR noise) and opt-in content capture (it would break
the rule above that no prompt or answer is recorded).

## Caches

All under `data/.cache/` (git-ignored), all keyed by content, never by path, so moving the repository costs nothing.

| Folder | Holds | Key |
|---|---|---|
| `*.md` at the root | vision transcriptions of image-only pages | file content hash + page |
| `embeddings/` | query embeddings (`QueryEmbeddingCache`) | embedding model + text |
| `rerank/` | cross-encoder scores (`CachedReranker`) | what the server runs + query + passage |
| `extraction/` | raw extraction completions that parsed, spec and pinout (`ExtractionCache`) | model, prompt, schema, document text (pinout: plus component id and name) |

## Evaluation

- `eval-retrieval` (`eval/retrieval.jsonl`, 152 labelled cases, English and Ukrainian twins): recall@k and MRR, embeddings only, no Claude.
  Baselines and the experiment log are in `EVALS.md`; paste a baseline from `--report`, never by hand.
- `eval` (`eval/questions.jsonl`): end to end through the agent, scored by `EvalScorer` on language-neutral expected and forbidden tokens;
  `neg-*` cases must be refused. `--record` saves a cassette per case (tool calls with a hash of each result, the answer text);
  `--replay` plays it back with no Claude call: the recorded calls run on the real `AdvisorTools`, so dispatch, retrieval and
  `GroundingCheck` are exercised, while the answer text is fixed. A changed tool result (search `score`s are left out of the hash) or a changed user message is printed as `drift`, and the fix is to
  record the case again. An unreadable cassette is `ERR`. A missing cassette or a changed question is `SKIP`. A case that threw counts as attempted and
  not passed (`EvalTally`) and makes the exit code 1. `search_docs` in replay needs Qdrant and the embeddings running. The tool trace behind a
  cassette (`AdvisorTools.Invocations`) is off unless a recorder turns `TraceInvocations` on. Replay guards the plumbing; it cannot change what the
  scorer says about an answer.
- `--local` runs the same loop on a small local model through `Chat.Ollama`. It exercises the loop, strict arguments, grounding and rollback
  with no key; its answers are not a quality baseline, and `--local --record` is refused because cassettes hold Claude's answers.

## Opt-in retrieval pieces

None of these is used by `search_docs`; each is reachable from `search` or `eval-retrieval` and has a result in `EVALS.md`.

| Piece | Flag | Result |
|---|---|---|
| Hybrid search (dense + BM25 sparse, RRF) | `--mode hybrid` | ties dense: recall +0.00, MRR −0.00 to −0.02 depending on language; best on identifiers |
| `VectorStore/PartNumberDetector` (hybrid for a query naming a part number or setting, dense for the rest; skips catalog component names via `ComponentRouter.IsName`) | `--mode auto` | recall 0.94 → 0.95, MRR 0.89 → 0.92, all from 6 part-number cases; `search_docs` still dense |
| Cross-encoder reranker (`Rerank.Tei`) | `--rerank` | trades some cases for others; slow on CPU |
| Semantic and small-to-big chunking | `ingest --chunking ...` | did not beat structural |
| `Catalog/ComponentRouter` as a filter (the one catalog part a question names; `AdvisorTools.RouteToNamedComponent`) | `eval-retrieval --route` | changed nothing; its `NamedIds` feeds the coverage hint, which is on |
| `Agent/QueryGlossary` (uk→en stems) as part of a dense query | `eval-retrieval --expand` | no gain on `uk` |
| `QueryGlossary` terms as hybrid sparse text only (`SearchQuery.SparseText`) | `--mode hybrid --expand-sparse` | lifts `uk` to the dense level, not past it |

## Decisions

Each decision is recorded as an ADR in [docs/adr](docs/adr/README.md): the context, the alternatives that were rejected, the
consequences and the condition that would reopen it. The ones that shape this file:

- **Code decides, the model explains.** Rules, estimator, sizer and wiring planner are plain C# over the typed catalog, and `Unknown`
  is a verdict. [ADR-0003](docs/adr/0003-agentic-rag-over-typed-catalog.md)
- **The Claude loop is not behind `IChatClient`.** The seam is the turn-level `IModelConversation`, so grounding, retry and rollback stay
  provider-free. [ADR-0004](docs/adr/0004-single-agent-hand-written-tool-loop.md),
  [ADR-0029](docs/adr/0029-domain-project-and-model-conversation-port.md)
- **Dense retrieval is the default.** Hybrid, reranking, chunking variants, routing and the glossary stay opt-in until `EVALS.md` shows a
  gain. [ADR-0018](docs/adr/0018-dense-retrieval-default-experiments-opt-in.md),
  [ADR-0031](docs/adr/0031-labelled-retrieval-set-first.md)
- **Strict tool schemas within the 16-nullable budget.** [ADR-0010](docs/adr/0010-strict-tool-schemas-16-nullable-budget.md)
- **A user's PDF is untrusted at every step** and lives in one conversation only.
  [ADR-0026](docs/adr/0026-attached-pdf-lives-in-conversation.md), [ADR-0027](docs/adr/0027-attached-pdf-is-untrusted.md)
- **Cloud SDKs stop at Infrastructure**, and each embedding provider is an adapter project.
  [ADR-0021](docs/adr/0021-core-holds-no-cloud-sdk.md), [ADR-0028](docs/adr/0028-embedding-providers-as-adapter-projects.md)
- **Cache by content, and only what was validated.** [ADR-0024](docs/adr/0024-content-keyed-disk-caches.md)
- **Experiments that did not win stay as opt-in code with their numbers.**
  [ADR-0018](docs/adr/0018-dense-retrieval-default-experiments-opt-in.md)
