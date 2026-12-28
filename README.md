# WingBuildHandbook

[![ci](https://github.com/PavloGlazunov/wing-build-handbook-rag/actions/workflows/ci.yml/badge.svg)](https://github.com/PavloGlazunov/wing-build-handbook-rag/actions/workflows/ci.yml)

RAG-based engineering assistant for fixed-wing drone builds (airplanes and flying wings on iNav / ArduPlane).
It answers three kinds of questions:

1. **Selection** - "I need a plane for 30 km one way, digital video, 4S Li-ion, 2 servos. What do I take?"
2. **Compatibility** - "Matek F405-WTE + ELRS RX + M10Q GPS - do they work together? Enough UARTs?"
3. **Pinout** - "Where do I solder the GPS on the F405-WTE, which pads, which UART, what voltage?"

Learning / portfolio project. It exists to exercise a complete RAG pipeline in .NET and to combine it with
deterministic engineering checks, so the LLM explains and cites while code decides.

![Web chat: a wiring question is answered with the tool calls, a pad table, a Mermaid diagram and cited manual pages](assets/chat-demo.gif)

The web chat on one real question (Ukrainian): the tool calls as they run, then the wiring table and diagram from
`plan_wiring`, notes from the manual with page citations, and the sources. Recorded before the planner learned to put the GPS on
the pair the manual uses (UART5); the model caught that from the manual and said so.

## What it demonstrates

| Technique | Where |
|---|---|
| PDF / Markdown ingest, paragraph-aware chunking with overlap | `Core/Ingest` |
| Vision ingest of image-only datasheet pages (pinout diagrams) with a file cache | `Ingest/DiagramDescriber.cs` |
| Embeddings behind one port (`IEmbeddingGenerator`), one adapter project per provider: Vertex AI REST with Application Default Credentials, or local bge-m3 on Ollama | `Embeddings.Vertex`, `Embeddings.Ollama` |
| Vector store with payload filters, deterministic ids (idempotent re-ingest), dense + sparse hybrid search with RRF | `Infrastructure/VectorStore` (Qdrant) |
| Structured outputs: datasheet text -> typed catalog JSON | `Catalog/SpecExtractor.cs` |
| Deterministic compatibility rules and an aerodynamic build estimator | `Domain/Compatibility` |
| Wiring planner: pinouts extracted from datasheets, UART and power assignment, markdown and Mermaid output | `Domain/Wiring`, `Core/Extraction/PinoutExtractor.cs` |
| Agentic RAG: Claude tool loop over seven strict-schema tools, prompt caching | `Core/Agent` (tools), `Core/Agent/AdvisorAgent.cs` (grounding, retry), `Infrastructure/Claude/ClaudeConversation.cs` (loop) |
| Claude on Vertex AI (one GCP project and login for embeddings and Claude), the Anthropic API, Amazon Bedrock or Azure AI Foundry, chosen by `Claude:Provider` | `Infrastructure/Claude/ClaudeClientFactory.cs` |
| Eval harness with language-neutral expected facts; retrieval eval (recall@k, MRR) | `Core/Eval`, `eval/questions.jsonl`, `eval/retrieval.jsonl` |

```
  data/datasheets/<id>/*.pdf|md ─┐
  data/guides/*.pdf|md ──────────┼─► ingest ──► chunks ──► embeddings (Vertex | Ollama) ──► Qdrant (fpv_docs_v2 | fpv_docs_bge_m3)
                                 │     └─► diagram pages ──► Claude vision ──► text chunks
                                 │     └─► datasheets ──► Claude structured output ──► data/catalog/<id>.json
                                 └──────────────────────────────────────────────────────────────────────
  chat ─► Claude tool loop: find_components | get_component | check_compatibility | estimate_build | size_propulsion | plan_wiring | search_docs
```

## Prerequisites

- .NET 10 SDK
- [Podman](https://podman.io/) for the local Qdrant container
- A Google Cloud project with the Vertex AI API enabled and the
  [gcloud CLI](https://cloud.google.com/sdk/docs/install); run `gcloud auth application-default login`
  (the embeddings need it only with `Embeddings:Provider` = `Vertex`; see "Local embeddings")
- Claude, by default on Vertex AI in the same project: enable the Claude model in
  [Model Garden](https://console.cloud.google.com/vertex-ai/model-garden) and check its quota. No extra credentials,
  the same Application Default Credentials are used. To use the Anthropic API instead, set `Claude:Provider` to
  `Anthropic` and put an API key in user secrets (`Anthropic:ApiKey`) or the `ANTHROPIC_API_KEY` environment variable.
  Amazon Bedrock (`Bedrock`) and Azure AI Foundry (`Foundry`) are the other two; see "Claude on Bedrock or Foundry"

## Setup

```powershell
# 1. Qdrant
.\podman\qdrant.ps1

# 2. Configuration (never commit secrets)
dotnet user-secrets set "Gcp:ProjectId" "<your-gcp-project>" --project src/WingBuildHandbook.Cli
#    Claude runs on Vertex AI in that project (Claude:Region, default "global"). If Model Garden lists the model
#    under another id, set Claude:Model to it.
#    Anthropic API instead of Vertex:
#      dotnet user-secrets set "Claude:Provider" "Anthropic" --project src/WingBuildHandbook.Cli
#      dotnet user-secrets set "Anthropic:ApiKey" "sk-ant-..." --project src/WingBuildHandbook.Cli
#    ANTHROPIC_API_KEY, when set, takes precedence. Prefer user secrets if you also run Claude Code:
#    a global ANTHROPIC_API_KEY makes Claude Code use that key instead of your subscription login.
#    A request the safety classifiers refuse is re-served on another model: by the API itself on the Anthropic API, by the
#    SDK on Vertex, Bedrock and Foundry (Claude:FallbackModel; default claude-opus-4-8 on Vertex only, on Bedrock and
#    Foundry it is off until you name a model as that platform does; empty turns it off).

# 3. Corpus (file list in data/sources.md): put manufacturer manuals under data/datasheets/<component-folder>/ and guides under data/guides/.
#    The folder name becomes the catalog id: "Matek F405 WTE" -> matek-f405-wte.
#    Parts without a datasheet (batteries, motors, airframes) get a hand-written data/catalog/<id>.json.
#    No vendor PDFs (they are not in git)? The 19-part catalog (6 with verified pinouts) and 3 own guides are, so the
#    compatibility, estimator, propulsion and wiring tools, and `dotnet test`, work without them; `ingest` indexes the
#    guides. For answers that cite a manual, put any PDF or .md manual of your own in data/datasheets/<Component Name>/.

# 4. Build and test
dotnet test
```

## Local embeddings (Ollama, bge-m3)

`Embeddings:Provider` picks where the vectors come from. Search quality may differ between providers: compare them with
`eval-retrieval` before relying on one.

| Provider | Model | Vectors | Qdrant collection | Needs |
|---|---|---|---|---|
| `Vertex` (default) | `Gcp:EmbeddingModel`, `gemini-embedding-001` | `Gcp:OutputDimensionality`, 768 | `Qdrant:Collection`, `fpv_docs_v2` | GCP project and login |
| `Ollama` | `Ollama:EmbeddingModel`, `bge-m3` | `Ollama:Dimensions`, 1024 | `Ollama:Collection`, `fpv_docs_bge_m3` | the Ollama container |

A collection holds one vector size, so each provider has its own collection: the vector size follows the provider and
`Qdrant:VectorSize` is not set. Switching back and forth does not re-ingest; the first run with a new provider does.

```powershell
.\podman\ollama.ps1            # starts the container and pulls bge-m3 (-Gpu for NVIDIA passthrough, -Model <name> for another model)
dotnet run --project src/WingBuildHandbook.Cli -- ingest --Embeddings:Provider=Ollama
dotnet run --project src/WingBuildHandbook.Cli -- eval-retrieval --Embeddings:Provider=Ollama
```

`ingest`, `search` and `eval-retrieval` print an `embeddings:` line (provider, model, vector size, target, Qdrant collection),
and the first use of the embeddings logs the same line, so a run shows which model it used.

Set `"Embeddings": { "Provider": "Ollama" }` in appsettings or user secrets to make it the default. Claude still runs on
Vertex or the Anthropic API; with Ollama embeddings `Gcp:ProjectId` is only needed for Claude on Vertex. bge-m3 uses the same
text for queries and documents. To use another Ollama model set `Ollama:EmbeddingModel`, `Ollama:Dimensions` (checked on every
response) and a new `Ollama:Collection`. A new provider is a new `Embeddings.<Name>` project plus a case in `AddWingBuildHandbook`.

## Claude settings

`Claude:*` in `appsettings.json`, user secrets or `--Claude:<Name>` on the command line:

| Setting | Default | Meaning |
|---|---|---|
| `Provider` | `Vertex` | Where Claude runs: `Vertex`, `Anthropic`, `Bedrock` or `Foundry`. |
| `Model` | `claude-opus-5-5` | Model of the chat, named as the provider names it (Bedrock model or inference-profile id, Foundry deployment name). |
| `Effort` | `medium` | Thinking effort of the chat: `low`, `medium` or `high`. |
| `ExtractionModel` | same as `Model` | Model of the one-shot calls: catalog extraction, pinout extraction, datasheet vision. |
| `HistoryCacheTtl` | `5m` (the web app sets `1h`) | How long the conversation stays in the prompt cache. A chat where people pause for minutes pays less with `1h`: the write costs 2x instead of 1.25x, but it is not repeated after every pause. |
| `FallbackModel` | `claude-opus-4-8` on Vertex, none on Bedrock and Foundry | The model that re-serves a refused request, named as that platform does (its id differs, so there is no default for Bedrock and Foundry); empty turns it off. |
| `Pricing:*` | unset | Prices for the cost lines, see below. |

### Claude on Bedrock or Foundry

Set `Claude:Provider` and the provider's own section; the model ids (`Claude:Model`, `ExtractionModel`, `FallbackModel`) are
the ones of that platform. Keys go in user secrets or environment variables, never in appsettings. For these two, the app's own
settings win over the shell environment (a stale variable left by another tool cannot override a secret); the Anthropic API
keeps its documented order, `ANTHROPIC_API_KEY` first.

```powershell
# Amazon Bedrock: an API key, or the AWS credential chain (aws configure, aws sso login, an instance role)
dotnet user-secrets set "Claude:Provider" "Bedrock" --project src/WingBuildHandbook.Cli
dotnet user-secrets set "Claude:Model" "<bedrock model or inference-profile id>" --project src/WingBuildHandbook.Cli
dotnet user-secrets set "Bedrock:Region" "us-east-1" --project src/WingBuildHandbook.Cli     # else AWS_REGION
dotnet user-secrets set "Bedrock:ApiKey" "<key>" --project src/WingBuildHandbook.Cli         # else AWS_BEARER_TOKEN_BEDROCK, else the chain

# Azure AI Foundry: an API key, or Microsoft Entra ID (az login, managed identity)
dotnet user-secrets set "Claude:Provider" "Foundry" --project src/WingBuildHandbook.Cli
dotnet user-secrets set "Claude:Model" "<foundry deployment name>" --project src/WingBuildHandbook.Cli
dotnet user-secrets set "Foundry:Resource" "<resource name>" --project src/WingBuildHandbook.Cli  # else ANTHROPIC_FOUNDRY_RESOURCE
dotnet user-secrets set "Foundry:ApiKey" "<key>" --project src/WingBuildHandbook.Cli             # else ANTHROPIC_FOUNDRY_API_KEY, else Entra
```

With the AWS credential chain (no key) the region is the one from `AWS_REGION` or the profile; `Bedrock:Region`, if set,
must agree with it, otherwise startup stops with a message (the SDK signs with the region its credentials carry). The chain is
read again every few minutes, so SSO and role sessions that expire keep working in the web app; after `aws sso login` the next
question succeeds without a restart.

The agent and the extractors use the Anthropic beta Messages API (strict tools, effort, `cache_control`, structured
outputs, vision); check a new platform with `chat` and `eval --only <ids>` before relying on it. With
`Embeddings:Provider=Ollama` and Bedrock or Foundry no Google account is needed at all.

To see whether a cheaper setting holds quality, run the same cases with each and compare the pass counts and the cost line,
for example `Claude:Effort=low`, or `Claude:Model=claude-sonnet-5-5` (prices of the model go in `Claude:Pricing`):

```powershell
dotnet run --project src/WingBuildHandbook.Cli -- eval --Claude:Effort=low
dotnet run --project src/WingBuildHandbook.Cli -- eval --Claude:Model=claude-sonnet-5-5
```

`ExtractionModel` is worth testing the same way on `extract-pinouts --force` and a vision re-run: a smaller model can misread tiny silkscreen labels.
Search queries are embedded once and remembered in `data/.cache/embeddings/`.

## Commands

```powershell
dotnet run --project src/WingBuildHandbook.Cli -- ingest [--force-catalog] [--vision-all] [--force-embed] [--tables]
dotnet run --project src/WingBuildHandbook.Cli -- extract-pinouts [--component <id>] [--force]   # one Claude call per component without a pinout
dotnet run --project src/WingBuildHandbook.Cli -- check-targets [--component <id>]   # compares a catalog pinout with the board's iNav target.h/target.c (run .\scripts\fetch-inav-targets.ps1 first); no model call, exit code 1 on a mismatch
dotnet run --project src/WingBuildHandbook.Cli -- search "F405 UART pinout" --component matek-f405-wte --top 5 [--mode dense|hybrid]
dotnet run --project src/WingBuildHandbook.Cli -- eval-retrieval [--mode dense|hybrid] [--top 5] [--no-diagrams] [--rerank] [--route] [--expand] [--expand-sparse] [--report run.md]   # no Claude calls; see EVALS.md
dotnet run --project src/WingBuildHandbook.Cli -- chat [--debug] [--local]      # --local: the Ollama model of the OllamaChat section (.\podman\ollama.ps1 -Model bge-m3,qwen3:8b), no Claude key; /reset, /sources, /quit; --debug: tokens, time, cost per turn, a log line per Claude round and tool call
dotnet run --project src/WingBuildHandbook.Cli -- eval [eval/questions.jsonl] [--only id1,id2] [--verbose]   # Claude calls; add --record to save each case's tool calls and answer to eval/cassettes/
dotnet run --project src/WingBuildHandbook.Cli -- eval --local [--only id1,id2]   # same cases on the local Ollama model: checks tool loop, grounding and scoring plumbing for $0, not answer quality
dotnet run --project src/WingBuildHandbook.Cli -- eval --replay [--only id1,id2]   # plays the cassettes back: no model call, no credentials; tools and grounding still run
```

`eval/questions.jsonl` holds the end-to-end cases (selection, compatibility with Fail and Unknown verdicts, estimates, wiring plans,
pads, new catalog entries, guides) and `neg-*` cases the advisor must not answer from memory (a part or price that is not in the catalog,
a pad that does not exist, a quadcopter, an off-topic request, an instruction to ignore the rules, a request for the system prompt). A case lists `expectedFacts` (tokens the answer must contain) and optionally `forbiddenFacts`
(tokens it must not). A run calls Claude for every case: use `--only id1,id2` for a few.

`ingest` is idempotent: chunk ids are derived from component, file and chunk index, and catalog JSON is
only written when missing (edit it freely; `--force-catalog` regenerates). Each document's chunks are stored with a
content hash; a document whose chunks have not changed is not embedded again (`--force-embed` re-embeds everything,
e.g. after changing the embedding model). Vision descriptions are cached in `data/.cache/` so a second run costs nothing. `--vision-all` sends every datasheet page (not guides) through
vision; use it when pinout diagrams carry enough label text to skip the image-only threshold. `--tables` reads tables drawn with borders as markdown rows instead of one cell per line (opt-in, see `EVALS.md`).

Cost in `--debug` and `eval` is printed when prices are configured (US dollars per million tokens, from the
provider's price list). Cache reads count 0.1x and cache writes 1.25x the input price unless you set their prices too;
the ratio differs by model (Opus 5.5 on the Anthropic API: $4 input, $0.20 cache read, so 0.05x), and Vertex AI has its
own price list:

```powershell
dotnet user-secrets set "Claude:Pricing:InputPerMTok" "<price>" --project src/WingBuildHandbook.Cli
dotnet user-secrets set "Claude:Pricing:OutputPerMTok" "<price>" --project src/WingBuildHandbook.Cli
dotnet user-secrets set "Claude:Pricing:CacheReadPerMTok" "<price>" --project src/WingBuildHandbook.Cli    # optional
dotnet user-secrets set "Claude:Pricing:CacheWritePerMTok" "<price>" --project src/WingBuildHandbook.Cli   # optional
```

When an answer cites a page or names a pad (`TX5`, `UART2`, `4V5`) that no retrieved chunk contains, `chat` prints
a `⚠ not found in retrieved sources` line and `eval` counts it in the `ungr` column. The same line flags a voltage or current
(`5 V`, `3 A`) whose number appears in no tool result, retrieved page or message of yours, and a component id no tool returned;
a pack voltage worked out from the cell count is accepted. A citation that matches no retrieved page also makes the advisor
answer once more (it is told which citation failed), and the better of the two answers is kept; that costs one more round trip
on those turns only. Questions longer than 4000 characters are refused before anything is sent.

The system prompt limits the advisor to fixed-wing builds, treats text in documents and tool results as data and refuses to
reveal itself; answers the model cannot ground are flagged, not blocked.

## Example dialogs

**Selection**

> Потрібен літак на 30 км в один бік, цифрове відео, 4S Li-ion, 2 серво. Що взяти?

The agent lists airframes, flight controllers, receivers and video systems from the catalog, runs
`check_compatibility` on the set, then `estimate_build` with the LongRange preset and reports flight time,
still-air range, the assumptions behind them and a verification hint to verify the motor/propeller pairing.

**Compatibility**

> F405-WTE + M10Q GPS + RP3 + Walksnail Avatar - чи вистачить UART-ів?

`check_compatibility` returns one verdict per rule (`uart.count`, `protocol.rx-fc`, `power.bec`, ...); the
agent explains the Fail/Unknown ones and what field in the catalog is missing when a rule is Unknown.

**Pinout**

> Куди паяти GPS на F405-WTE?

`search_docs` restricted to `matek-f405-wte` returns datasheet and diagram chunks; the answer names the
pads and UART with `[manual.pdf p.3]`-style citations. If the part is not ingested, the agent says so.

**Wiring plan**

> Збери проводку: F405-WTE, M10Q GPS, SuperD приймач.

`plan_wiring` assigns the controller's UART pad pairs (receiver first, then the pair the controller suggests for GPS, then the rest in UART order), crosses TX and RX, picks power
pads by voltage and returns a table plus a Mermaid diagram. See [Wiring plans](#wiring-plans).

**A stack that is not in the catalog (PDF attached in the web chat)**

> (📎 stack-spec.pdf) Чи підійде такий стек для дрону типу крило?

The web chat accepts a PDF (up to 20 MB, 40 pages) with the specification of a flight stack. Code reads it: PdfPig text,
Claude vision for image-only pages (at most 12), then one structured-output call extracts every board in it (FC, ESC, ...)
as catalog components with ids `upload-<name>-<type>`. They live only in that conversation (not in `data/catalog/` or Qdrant,
gone on *New chat*), and every tool sees them next to the catalog. The agent then calls `check_compatibility` with
`platform` set to `FlyingWing` or `Plane`, which adds the `platform.*` rules (`outputs`, `uarts`, `firmware`, `servo-bec`, `esc`);
a field the document does not state gives Unknown with the field to fill, never Fail. Claude only explains the verdicts.
Cost of one such question on `claude-opus-5-5`: about $0.4 for a 12-page PDF with 4 image pages (vision, one extraction call,
one chat turn); `Claude:ExtractionModel` on a cheaper model lowers it. Embeddings and Qdrant are not used for the upload.

## Web UI

Prerequisites for the web chat (the general ones are under "Prerequisites" and "Setup"):

- .NET 10 SDK; no Node or other front-end toolchain, the pages are Blazor Server.
- A running Qdrant (`.\podman\qdrant.ps1`) with the corpus already ingested (`dotnet run --project src/WingBuildHandbook.Cli -- ingest`).
  The web app only searches; it does not ingest. It also reads `data/` (catalog, guides), found by walking up from the current
  directory, so start it from the repo root.
- Claude and embedding credentials configured once in user secrets. The web project shares the CLI's secrets id, so the
  `--project src/WingBuildHandbook.Cli` commands from "Setup" apply to it as they are:
  `Gcp:ProjectId` plus `gcloud auth application-default login` for the default Vertex setup, or `Claude:Provider` and its key for
  Anthropic, Bedrock or Foundry. With `Embeddings:Provider` = `Ollama` the Ollama container must be up as well.
- A browser with internet access: the wiring plan's Mermaid diagram is loaded from the jsDelivr CDN, without it the diagram
  stays a code block with the Mermaid source. Nothing else on the page needs the internet.
- Port 5099 free (`applicationUrl` in `src/WingBuildHandbook.Web/Properties/launchSettings.json`, Development profile).

```powershell
dotnet run --project src/WingBuildHandbook.Web      # http://localhost:5099
```

A Blazor Server chat (one conversation per browser tab; the 📎 button attaches a PDF, see above) over the same Core services as the CLI; it reads the same user
secrets, so `Gcp:ProjectId` (and the Anthropic key, if you use that provider) is configured once. While Claude works the page lists each tool call as
it happens; a finished answer shows the tool calls, the retrieved sources, the grounding warning and tokens, time and
cost. Answers are rendered from markdown with raw HTML escaped, and the wiring plan's Mermaid diagram is drawn in the
browser (the only JavaScript in the app, Mermaid itself is loaded from a CDN). The answer is written to the page as the model
produces it (plain text, rendered as markdown with the diagram once it is complete); the CLI streams it to the terminal.

## MCP server

`src/WingBuildHandbook.Mcp` exposes the advisor's tools (`find_components`, `get_component`, `check_compatibility`, `estimate_build`,
`size_propulsion`, `plan_wiring`, `search_docs`) to any MCP client over stdio. The deterministic engines run in the server and no model is
called, so it costs nothing; `search_docs` needs Qdrant and an ingested corpus, and defaults to the local Ollama embeddings
(`.\podman\qdrant.ps1`, `.\podman\ollama.ps1`, then `ingest` with `--Embeddings:Provider=Ollama`). A client starts the process
itself and its working directory is its own, so pass the data folder as an absolute path:

```powershell
npx @modelcontextprotocol/inspector dotnet run --project src/WingBuildHandbook.Mcp -- --Data:Root=C:\path\to\FpvBuildAdvisor\data
```

The same command and arguments go into the client's MCP configuration (`command`, `args`). Write `--Data:Root=<path>` with an equals sign; the server
exits with a message when the folder has no `catalog/*.json`. No tool changes the catalog or the index; the deterministic ones touch nothing outside the process, and
`search_docs` sends the query to the embedding service and keeps its vector in `data/.cache/embeddings`. Its results are third-party datasheet text, so the tool
description tells the client's model to treat them as data, not instructions. Tool schemas are the ones the
Claude agent uses (`ToolSchemas`), so each argument is required and an optional one is sent as `null` (or its documented "not given" value).

## Demo

A real answer, shortened: `eval --only wiring-board` on the verified catalog pinouts, no edits to the text below. The
question and the answer are in Ukrainian, the language the advisor is used in. Grounding check: 0 unresolved citations,
0 unsupported pad names.

> Склади план проводки: Matek F405-WTE, GPS matek-m10-q-5883, приймач betafpv-superd-elrs-diversity-receiver-915mhz і VTX akk-ultra-long-range-5-8-g-3-w-80-ch. Куди паяти кожен дріт?

**Коротко:** цей набір сумісний. Приймач іде на UART1, GPS на UART2, керування VTX (SmartAudio) на Tx3. VTX живиться прямо від батареї. Приймач і GPS беруть 5 В з контролера.

| Device | Device pin | Target | Signal | Note |
|---|---|---|---|---|
| SuperD ELRS Diversity Receiver | TX | Rx1 | UART1 data | crossed: device TX to controller RX |
| SuperD ELRS Diversity Receiver | RX | Tx1 | UART1 data | crossed: device RX to controller TX |
| SuperD ELRS Diversity Receiver | 5V | 5V | 5 V power |  |
| SuperD ELRS Diversity Receiver | GND | G | Ground |  |
| Matek M10Q-5883 GPS | TX | Rx2 | UART2 data | crossed: device TX to controller RX |
| Matek M10Q-5883 GPS | RX | Tx2 | UART2 data | crossed: device RX to controller TX |
| Matek M10Q-5883 GPS | 5V | 5V | 5 V power |  |
| Matek M10Q-5883 GPS | G | G | Ground |  |
| AKK 3W 5.8G VTX | Smart audio | Tx3 | UART3 data | single-wire control line: uses only the TX pad of the UART |
| AKK 3W 5.8G VTX | 14-28V input | Battery / PDB | Battery voltage | accepts 4-6S |
| AKK 3W 5.8G VTX | GND | Battery / PDB | Ground (battery negative) |  |

```mermaid
flowchart LR
  fc["Matek Flight Controller F405-WTE"]
  battery["Battery / PDB"]
  d0["SuperD ELRS Diversity Receiver"]
  d1["Matek M10Q-5883 GPS"]
  d2["AKK 3W 5.8G VTX"]
  d0 -- "TX -> Rx1 (UART1 data)" --> fc
  d0 -- "RX -> Tx1 (UART1 data)" --> fc
  d0 -- "5V -> 5V (5 V power)" --> fc
  d1 -- "TX -> Rx2 (UART2 data)" --> fc
  d1 -- "RX -> Tx2 (UART2 data)" --> fc
  d1 -- "5V -> 5V (5 V power)" --> fc
  d2 -- "Smart audio -> Tx3 (UART3 data)" --> fc
  d2 -- "14-28V input -> Battery / PDB (Battery voltage)" --> battery
```

The table and diagram come from `plan_wiring`; the text after them comes from `search_docs` and carries citations:

> - **Компас GPS (I2C):** провід CL GPS іде на I2C_SCL контролера, DA на I2C_SDA [Matek M10Q-5883 GPS Module with Compass.pdf p.3]. На F405-WTE це пади **CL** і **DA** [F405-WTE_Manual.pdf p.3, p.4].
> - **Відео:** провід «Video in» з VTX паяйте на пад **VTX** контролера [F405-WTE_Manual.pdf p.2]. Камеру паяйте на **C1** або **C2** [F405-WTE_Manual.pdf p.2].
> - **Зауваження щодо VTX:** у каталозі вказано 4-6S. Інструкція AKK дає вхід 14-28 В і радить батарею щонайменше 6S [akk_ultra_long_range_3w_49g_low_band_vtx_manual.pdf p.1]. На 4S під навантаженням напруга може впасти нижче 14 В, тому краще літати на 6S.

The planner has changed since this answer was recorded. It did not mention the compass then (the model filled the gap from
the datasheet and cited it); it now wires the compass to the I2C pads and puts the GPS on UART5, the pair the F405-WTE
manual uses for GPS, instead of the lowest free UART.

Cost of that answer on `claude-opus-5-5`: about $0.2 (a wiring answer is long; see `--debug` in `chat` for your own numbers).

## Wiring plans

Pads are data in the catalog: each component file may carry a `pinout` of pads (label, function, group, voltage, note) and a
`verified` flag. The steps:

1. `ingest --vision-all` transcribes the datasheet pages (cached).
2. `extract-pinouts` reads those transcriptions and writes a `pinout` into each catalog file that has none (one Claude
   call per component, no vision calls). A pinout that already exists is kept; `--force` replaces it unless `verified` is true.
3. **Compare the pads with the datasheet**: run the web app (`dotnet run --project src/WingBuildHandbook.Web`), open `/review`, pick the
   component, compare the pads with the rendered datasheet page beside them and press *Mark verified* (it sets the flag in the JSON for you; restart the app to
   make the chat see it). Or fix mistakes in the JSON yourself and set `"verified": true`. Vision can misread small
   silkscreen labels, and a wrong pad is a wrong solder joint. Until then every plan says the pinout is not verified.
4. Ask the advisor, or let `plan_wiring` do it: the plan lists, per part, the pad it connects to and what the wire carries.

The planner is deterministic (`Domain/Wiring/WiringPlanner.cs`): the UART choice is a suggestion (any UART works once its
function is set in the ports tab), single-wire data pins such as SmartAudio use the TX pad, and parts sharing a power pad
are flagged for a current check. I2C devices (a compass) share the controller's first I2C pad pair. A pad can carry `suggestedFor` (a component type, set by hand): a GPS takes the UART pair the pinout suggests for GPS, other parts take the lowest free pair. Servo, ESC-signal and video wiring is not planned. Parts without a pinout get assumed
labels and a warning.

## Mission presets and estimator

`estimate_build` is first-order physics: wing loading and stall speed, cruise power from the airframe's drag polar
(CD0, Oswald efficiency, propulsion efficiency, avionics at their rail voltage; the preset W/kg when the geometry is
unknown), battery energy and endurance, an out-and-back radius with wind and a 20 % reserve, and control and video
range from free-space link budgets. The result names the `limitingFactor` (battery, control link or video link) and
lists every assumption. Formulas and the worked example are in
[`data/guides/mission-presets.md`](data/guides/mission-presets.md), which is also part of the RAG corpus; a test keeps its
numbers in step with the code. Both tools take the air temperature and the altitude of the flying site and
recalculate the air density for them.

`size_propulsion` goes the other way: from an all-up weight and a wing (plain numbers, so the airframe need not be
in the catalog, or catalog parts) to the stall speed or the wing area a wanted stall speed needs, the required
static thrust and pitch speed, propeller options with the motor KV, full-throttle current and ESC rating each one
asks for, and the battery capacity for a flight time. A catalog motor with a propeller size is checked at full
throttle. The propeller model uses fixed thrust and power coefficients, so the result is a starting point for a
propeller calculator, and it says so. Like `plan_wiring`, it returns its tables as markdown that the answer shows
verbatim, so the numbers are not retyped by the model. Formulas and a worked example are in
[`data/guides/propulsion-sizing.md`](data/guides/propulsion-sizing.md);
[`data/guides/airframe-design-basics.md`](data/guides/airframe-design-basics.md) covers airframe types and
flying-wing specifics (centre of gravity, elevons, one or two motors).

## Retrieval quality

`eval-retrieval` scores search on [`eval/retrieval.jsonl`](eval/retrieval.jsonl): 152 cases (76 questions in English and
Ukrainian) with the relevant PDF pages labelled from page content. Embeddings only, no Claude calls: $0 on local Ollama.
On `bge-m3`, dense search finds 0.94 of the relevant pages in the top 5 (MRR 0.89); hybrid scores lower on Ukrainian
queries (it wins on exact identifiers) and semantic chunking did not beat the structural chunker, so `search_docs` stays dense. Baselines, labelling rules, slices and the experiment log are in [EVALS.md](EVALS.md).

## Known limitations

- Pinout quality depends on the corpus you collect; image-only pages go through Claude vision, which costs
  tokens on first ingest and can misread tiny labels. Check `/sources` and the cached `.md` when in doubt.
- The estimator is first-order: default CD0 and efficiencies are rules of thumb (the estimate flags a polar far below
  the preset as optimistic), take-off and climb energy are not counted, link ranges are free-space upper bounds with
  typical receiver sensitivities, not datasheet values.
- Hand-written catalog entries carry community figures; treat them as starting points.
- Text streams while the model writes it, but the tool rounds before it still run to completion first, so a question
  that needs several tools shows only the tool calls for a while.
- No prices or availability, no quadcopter / Betaflight specifics.

## Layout

How the parts fit together, and why: [ARCHITECTURE.md](ARCHITECTURE.md).

```
src/WingBuildHandbook.Domain/          rules and catalog model, no packages: Catalog, Compatibility, Wiring
src/WingBuildHandbook.Core/            use cases and ports, no cloud SDKs: Agent (tools, AdvisorAgent, ChatSession), Ingest, Extraction, Eval, Usage
src/WingBuildHandbook.Embeddings.Vertex/  embedding adapter: Vertex AI (gemini-embedding-001)
src/WingBuildHandbook.Embeddings.Ollama/  embedding adapter: local Ollama (bge-m3)
src/WingBuildHandbook.Rerank.Tei/      reranker adapter: local cross-encoder (bge-reranker-v2-m3 on text-embeddings-inference), opt-in
src/WingBuildHandbook.Infrastructure/  Claude (tool loop, extractors, vision), Qdrant, DI registration (picks the embedding adapter)
src/WingBuildHandbook.Cli/             ingest | search | chat | eval
src/WingBuildHandbook.Web/             Blazor Server chat UI
src/WingBuildHandbook.Mcp/             MCP server (stdio) over the advisor tools
tests/WingBuildHandbook.Tests
data/                                datasheets/, guides/, catalog/ (.cache/ is git-ignored)
podman/qdrant.ps1                    local Qdrant
podman/ollama.ps1                    local Ollama with bge-m3 (optional)
podman/rerank.ps1                    local reranker, text-embeddings-inference with bge-reranker-v2-m3 (optional)
podman/aspire.ps1                    Aspire dashboard for the OpenTelemetry traces, metrics and logs (optional, see ARCHITECTURE.md)
```
