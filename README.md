# FpvBuildAdvisor

[![ci](https://github.com/PavloGlazunov/FpvPlaneBuildAdvisor/actions/workflows/ci.yml/badge.svg)](https://github.com/PavloGlazunov/FpvPlaneBuildAdvisor/actions/workflows/ci.yml)

RAG-based engineering assistant for fixed-wing drone builds (airplanes and flying wings on iNav / ArduPlane).
It answers three kinds of questions:

1. **Selection** - "I need a plane for 30 km one way, digital video, 4S Li-ion, 2 servos. What do I take?"
2. **Compatibility** - "Matek F405-WTE + ELRS RX + M10Q GPS - do they work together? Enough UARTs?"
3. **Pinout** - "Where do I solder the GPS on the F405-WTE, which pads, which UART, what voltage?"

Learning / portfolio project. It exists to exercise a complete RAG pipeline in .NET and to combine it with
deterministic engineering checks, so the LLM explains and cites while code decides.

## What it demonstrates

| Technique | Where |
|---|---|
| PDF / Markdown ingest, paragraph-aware chunking with overlap | `Core/Ingest` |
| Vision ingest of image-only datasheet pages (pinout diagrams) with a file cache | `Ingest/DiagramDescriber.cs` |
| Embeddings via Vertex AI REST with Application Default Credentials | `Core/Embeddings` |
| Vector store with payload filters, deterministic ids (idempotent re-ingest), dense + sparse hybrid search with RRF | `Core/VectorStore` (Qdrant) |
| Structured outputs: datasheet text -> typed catalog JSON | `Catalog/SpecExtractor.cs` |
| Deterministic compatibility rules and an aerodynamic build estimator | `Core/Compatibility` |
| Agentic RAG: Claude tool loop over five strict-schema tools, prompt caching, server-side fallbacks | `Core/Agent` |
| Eval harness with language-neutral expected facts; retrieval eval (recall@k, MRR) | `Core/Eval`, `eval/questions.jsonl`, `eval/retrieval.jsonl` |

```
  data/datasheets/<id>/*.pdf|md ─┐
  data/guides/*.pdf|md ──────────┼─► ingest ──► chunks ──► Vertex embeddings ──► Qdrant (fpv_docs_v2)
                                 │     └─► diagram pages ──► Claude vision ──► text chunks
                                 │     └─► datasheets ──► Claude structured output ──► data/catalog/<id>.json
                                 └──────────────────────────────────────────────────────────────────────
  chat ─► Claude tool loop: find_components | get_component | check_compatibility | estimate_build | search_docs
```

## Prerequisites

- .NET 10 SDK
- [Podman](https://podman.io/) for the local Qdrant container
- A Google Cloud project with the Vertex AI API enabled and the
  [gcloud CLI](https://cloud.google.com/sdk/docs/install); run `gcloud auth application-default login`
- An Anthropic API key, in user secrets (`Anthropic:ApiKey`) or the `ANTHROPIC_API_KEY` environment variable

## Setup

```powershell
# 1. Qdrant
.\podman\qdrant.ps1

# 2. Configuration (never commit secrets)
dotnet user-secrets set "Gcp:ProjectId" "<your-gcp-project>" --project src/FpvBuildAdvisor.Cli
dotnet user-secrets set "Anthropic:ApiKey" "sk-ant-..." --project src/FpvBuildAdvisor.Cli
#    ANTHROPIC_API_KEY, when set, takes precedence. Prefer user secrets if you also run Claude Code:
#    a global ANTHROPIC_API_KEY makes Claude Code use that key instead of your subscription login.

# 3. Corpus (file list in data/sources.md): put manufacturer manuals under data/datasheets/<component-folder>/ and guides under data/guides/.
#    The folder name becomes the catalog id: "Matek F405 WTE" -> matek-f405-wte.
#    Parts without a datasheet (batteries, motors, airframes) get a hand-written data/catalog/<id>.json.

# 4. Build and test
dotnet test
```

## Commands

```powershell
dotnet run --project src/FpvBuildAdvisor.Cli -- ingest [--force-catalog] [--vision-all]
dotnet run --project src/FpvBuildAdvisor.Cli -- search "F405 UART pinout" --component matek-f405-wte --top 5 [--mode dense|hybrid]
dotnet run --project src/FpvBuildAdvisor.Cli -- eval-retrieval [--mode dense|hybrid] [--top 5] [--no-diagrams]   # no Claude calls
dotnet run --project src/FpvBuildAdvisor.Cli -- chat [--debug]      # /reset, /sources, /quit; --debug: tokens, time, cost per turn
dotnet run --project src/FpvBuildAdvisor.Cli -- eval [eval/questions.jsonl] [--verbose]
```

`ingest` is idempotent: chunk ids are derived from component, file and chunk index, and catalog JSON is
only written when missing (edit it freely; `--force-catalog` regenerates). Vision descriptions are cached in
`data/.cache/` so a second run costs nothing. `--vision-all` sends every datasheet page (not guides) through
vision; use it when pinout diagrams carry enough label text to skip the image-only threshold.

Cost in `--debug` and `eval` is printed when prices are configured (US dollars per million tokens, from the
provider's price list; cache reads count 0.1x and cache writes 1.25x the input price):

```powershell
dotnet user-secrets set "Claude:Pricing:InputPerMTok" "<price>" --project src/FpvBuildAdvisor.Cli
dotnet user-secrets set "Claude:Pricing:OutputPerMTok" "<price>" --project src/FpvBuildAdvisor.Cli
```

When an answer cites a page or names a pad (`TX5`, `UART2`, `4V5`) that no retrieved chunk contains, `chat` prints
a `⚠ not found in retrieved sources` line and `eval` counts it in the `ungr` column.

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

## Mission presets and estimator

`estimate_build` is first-order physics: wing loading and stall speed, cruise power from the airframe's drag polar
(CD0, Oswald efficiency, propulsion efficiency, avionics at their rail voltage; the preset W/kg when the geometry is
unknown), battery energy and endurance, an out-and-back radius with wind and a 20 % reserve, and control and video
range from free-space link budgets. The result names the `limitingFactor` (battery, control link or video link) and
lists every assumption. Formulas and the worked example are in
[`data/guides/mission-presets.md`](data/guides/mission-presets.md), which is also part of the RAG corpus; a test keeps its
numbers in step with the code.

## Retrieval quality

`eval-retrieval` scores search on [`eval/retrieval.jsonl`](eval/retrieval.jsonl): 10 questions, each in English and
Ukrainian, with the relevant PDF pages labelled from page content. Embeddings only, no Claude calls, so a run costs
cents. Corpus: 9 documents, 216 chunks, top 5.

| Mode | recall@5 en | uk | all | MRR en | uk | all |
|---|---|---|---|---|---|---|
| dense (default) | 0.95 | 0.90 | 0.93 | 0.85 | 0.80 | 0.83 |
| hybrid (dense + sparse, RRF) | 0.95 | 0.95 | 0.95 | 0.88 | 0.63 | 0.76 |
| dense, diagrams excluded | 0.20 | 0.20 | 0.20 | 0.20 | 0.20 | 0.20 |
| hybrid, diagrams excluded | 0.20 | 0.20 | 0.20 | 0.20 | 0.10 | 0.15 |

- **Vision chunks carry the datasheet answers.** Without them only the 4 guide cases (0.20) are found; every
  pinout question needs the transcribed diagram pages.
- **Hybrid does not win, so `search_docs` stays dense.** Exact terms rescued three pad-name queries on the F405
  (recall 0.50 to 1.00) but two others got worse, and Ukrainian queries lose rank: their words do not occur in
  the English corpus, so the sparse side only adds noise to the fusion. Hybrid is available with `--mode hybrid` on
  `search` and `eval-retrieval`.
- **The set is small.** One case moves MRR by 0.05, so differences of about 0.03 are noise. Queries use the
  component filter, which the agent also passes, so numbers are higher than for an unfiltered search.

## Known limitations

- Pinout quality depends on the corpus you collect; image-only pages go through Claude vision, which costs
  tokens on first ingest and can misread tiny labels. Check `/sources` and the cached `.md` when in doubt.
- The estimator is first-order: default CD0 and efficiencies are rules of thumb (the estimate flags a polar far below
  the preset as optimistic), take-off and climb energy are not counted, link ranges are free-space upper bounds with
  typical receiver sensitivities, not datasheet values.
- Hand-written catalog entries carry community figures; treat them as starting points.
- Answers arrive when the tool loop finishes (no token streaming yet).
- No prices or availability, no quadcopter / Betaflight specifics.

## Layout

```
src/FpvBuildAdvisor.Core/   Catalog, Compatibility, Ingest, Embeddings, VectorStore, Agent, Eval, Claude
src/FpvBuildAdvisor.Cli/    ingest | search | chat | eval
tests/FpvBuildAdvisor.Tests
data/                       datasheets/, guides/, catalog/ (.cache/ is git-ignored)
docs/superpowers/           design spec and implementation plan
podman/qdrant.ps1           local Qdrant
```
