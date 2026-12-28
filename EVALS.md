# Evals

Two eval sets keep WingBuildHandbook honest, and they cost very different amounts to run:

| Set | File | What it scores | Calls | Cost per run |
|---|---|---|---|---|
| Retrieval | [`eval/retrieval.jsonl`](eval/retrieval.jsonl) | does `search_docs` find the pages that answer a question (recall@k, MRR) | embeddings only | $0 on Ollama, cents on Vertex |
| End to end | [`eval/questions.jsonl`](eval/questions.jsonl) | does the advisor's answer contain the expected facts and none of the forbidden ones | Claude for every case | real money: use `--only` |

Retrieval comes first. Chunking, embeddings, reranking, query rewriting and filters are all measured here, locally and for
free. A change only goes to the end-to-end set once it holds up on retrieval.

## Retrieval eval

### Running it

```powershell
.\podman\qdrant.ps1
.\podman\ollama.ps1
dotnet run --project src/WingBuildHandbook.Cli -- ingest --Embeddings:Provider=Ollama            # once, and after any chunking change
dotnet run --project src/WingBuildHandbook.Cli -- eval-retrieval --Embeddings:Provider=Ollama --report run.md
dotnet run --project src/WingBuildHandbook.Cli -- eval-retrieval --Embeddings:Provider=Ollama --mode hybrid
dotnet run --project src/WingBuildHandbook.Cli -- eval-retrieval --Embeddings:Provider=Ollama --no-diagrams
```

Options: `--top k` (default 5), `--mode dense|hybrid`, `--no-diagrams` (drops vision-transcribed chunks from the ranking),
`--expand` (appends the English glossary terms of a Ukrainian query, `Agent/QueryGlossary`), `--expand-sparse` (the same terms, hybrid sparse side only),
`--route` (a case with no filter searches only the one catalog component its query names; empty result falls back to unfiltered),
`--report file.md` (writes the markdown block used in [Baselines](#baselines): date, commit, embeddings, mode, corpus
size, one row per slice, and the cases that missed a page). Paste that block in here; never copy numbers by hand.

**Check the vision cache before an Ollama ingest.** The SuperD and Rush datasheets are image-only, so their text in the
index is Claude's vision transcription from `data/.cache/`. When that cache has no entry for the current PDF bytes,
`ingest` either calls Claude vision again (it costs money) or, without Claude credentials, fails those two documents and
leaves them out of the collection. Then every `vision` case scores 0. A healthy run prints `vision: 18 pages` and
`chunks: 145`, the same as the Vertex collection.

### Case format

One JSON object per line; lines starting with `//` are comments.

```json
{"id":"vx-f405-en","query":"How do I switch the F405-WTE servo rail Vx from 5V to 6V or 7.2V?","lang":"en",
 "relevant":[{"source":"F405-WTE_Manual.pdf","page":2}]}
{"id":"bind-superd-uk","query":"Як перевести приймач SuperD у режим біндингу?","lang":"uk",
 "componentId":"betafpv-superd-elrs-diversity-receiver-915mhz",
 "relevant":[{"source":"SuperD ELRS diversity RX - User Manual.pdf","page":7},{"source":"SuperD ELRS diversity RX - User Manual.pdf","page":15}],
 "tags":["vision"]}
```

| Field | Meaning |
|---|---|
| `id` | unique, ends in `-en` or `-uk`; the part before is shared by the two language twins |
| `query` | what a user would type, in that language |
| `lang` | `en` or `uk` |
| `componentId`, `docType` | optional search filters, the same ones `search_docs` passes |
| `relevant` | every page that answers the query: `source` is the file name as stored in the index, `page` the PDF page index (1-based), `null` for a markdown guide |
| `tags` | optional slices: `part-number`, `multi-doc`, `vision`, `uk-source` |

`RepoRetrievalSetTests` enforces the shape: unique ids, an `en` and a `uk` twin for every question with identical filters,
labels and tags, page numbers on PDFs and `null` on markdown, known tags only, at least 100 cases.

### Labelling rules

- **Label from the page, not from search output.** Read the page text (or the vision transcription the index holds for
  image-only pages) and list every page that answers the question. Labelling from what search returned would only
  measure agreement with the current search.
- **A page answers when it gives the fact, not when it mentions the topic.** "Vx 5V, 6V or 7.2V option" on the spec page
  says the option exists; the layout page with the jumper says how. For "how do I switch Vx" only the layout page counts.
- **Keep each case to five relevant pages or fewer**, so recall@5 can reach 1.
- **Prefer unfiltered cases for small documents.** With a component filter the search ranks only that component's
  chunks: the M10Q has 4, the AKK manual 1, the F405-WTE 7. A filtered top 5 over that is close to the whole document, so
  it measures nothing. Filters are used where the document is big enough to rank (SuperD 50 chunks, Gemini 12). The
  unfiltered cases that name a component are also the test set for query routing (detecting the component and adding the
  filter automatically).
- **Write the Ukrainian twin as a Ukrainian user would ask**, not as a translation: польотник, пади, банки, забіндити,
  серво-шина. The corpus is mostly English, so these are the queries that test cross-language retrieval.
- **Tags** mark what a case exercises: `part-number` (exact identifiers like `SAM-M10Q-00B`, `fw_iterm_throw_limit`; the
  hybrid and BM25 experiments), `multi-doc` (the answer spans several documents; reranking), `vision` (the answer is only in
  a vision transcription), `uk-source` (the source document is in Ukrainian, so the English twin is the cross-language one).

### Composition

152 cases, 76 questions in two languages. 112 unfiltered, 36 with a component filter, 4 with a docType filter.

| Document | Questions |
|---|---|
| F405-WTE_Manual.pdf | 17 |
| INAV_Fixed_Wing_Setup_Guide.pdf | 15 |
| Matek M10Q-5883 GPS Module with Compass.pdf | 9 |
| SuperD ELRS diversity RX - User Manual.pdf (vision) | 6 |
| BAYCKRC Gemini RX manual | 6 |
| mission-presets.md | 6 |
| Модифікація RX під нестандартні-кастомі частоти .pdf (Ukrainian) | 5 |
| Rush_MaxSolo2_5W_5_8G.pdf (vision) | 4 |
| AKK ultra long range VTX manual | 4 |
| propulsion-sizing.md | 4 |
| airframe-design-basics.md | 4 |

A question that spans several documents is counted once per document.

### Reading the numbers

- recall@5 is the share of a case's relevant pages found in the first five hits; MRR is 1 / rank of the first relevant
  hit, not cut at five.
- One case moves the overall numbers by 1/140 ≈ 0.007. A slice of 6 cases (`multi-doc`) moves by 0.17 per case: read small
  slices case by case from the "not fully found" list, not as a percentage.
- Differences under about 0.02 overall are noise; repeat a run before believing one.

### Adding cases

1. Read the page (`search "<words>" --component <id>` shows chunk text with page numbers; for image-only pages read the
   cached transcription).
2. Write the English and the Ukrainian question; label every page that answers it.
3. `dotnet test --filter "FullyQualifiedName~RepoRetrievalSetTests"`.
4. Run `eval-retrieval` and look at the new cases: a miss can be a search weakness or a labelling slip; check the page
   again before keeping it.

## Baselines

Generated with `--report`. Corpus: 6 datasheets, 2 PDF guides, 3 markdown guides; 145 chunks. Embeddings run locally on
Ollama `bge-m3`. The chunk count is the whole collection, also when `--no-diagrams` drops diagram chunks from the ranking.

**Pre-commit baselines.** `286af98-dirty` is the parent commit plus uncommitted changes: that commit has only the old
20-case set, so these numbers cannot be reproduced from it. Once the 140-case set is committed, re-run the three
commands with `--report` and replace the blocks below (the heading then carries the commit that holds the set).

### 2026-12-17 · 286af98-dirty · Ollama bge-m3 · dense · top 5 · 145 chunks in collection

| Slice | Cases | recall@5 | MRR |
|---|---|---|---|
| all | 140 | 0.93 | 0.84 |
| en | 70 | 0.93 | 0.84 |
| uk | 70 | 0.92 | 0.84 |
| filter: component | 36 | 0.92 | 0.77 |
| filter: doctype | 4 | 0.83 | 0.83 |
| filter: none | 100 | 0.94 | 0.86 |
| tag: multi-doc | 6 | 0.69 | 1.00 |
| tag: part-number | 10 | 1.00 | 0.95 |
| tag: uk-source | 10 | 0.75 | 0.75 |
| tag: vision | 20 | 0.95 | 0.88 |

Not fully found (recall@5 < 1): antenna-gemini-en 0.00, antenna-gemini-uk 0.00, regulator-rx433-en 0.00, gps-wiring-en 0.33, gps-wiring-uk 0.33, density-en 0.50, flash-rx433-en 0.50, flash-rx433-uk 0.50, fw-f405-en 0.50, fw-f405-uk 0.50, led-superd-uk 0.50, outputs-f405-uk 0.50, regulator-rx433-uk 0.50, inav-gps-en 0.67, inav-gps-uk 0.67, navmodes-inav-uk 0.67, sbus-f405-uk 0.67, protocol-superd-en 0.75, protocol-superd-uk 0.75

### 2026-12-17 · 286af98-dirty · Ollama bge-m3 · hybrid · top 5 · 145 chunks in collection

| Slice | Cases | recall@5 | MRR |
|---|---|---|---|
| all | 140 | 0.91 | 0.80 |
| en | 70 | 0.93 | 0.84 |
| uk | 70 | 0.88 | 0.75 |
| filter: component | 36 | 0.88 | 0.71 |
| filter: doctype | 4 | 1.00 | 0.75 |
| filter: none | 100 | 0.91 | 0.83 |
| tag: multi-doc | 6 | 0.83 | 0.92 |
| tag: part-number | 10 | 1.00 | 0.93 |
| tag: uk-source | 10 | 0.80 | 0.65 |
| tag: vision | 20 | 0.89 | 0.79 |

Not fully found (recall@5 < 1): antenna-gemini-en 0.00, antenna-gemini-uk 0.00, elrs-f405-uk 0.00, led-superd-uk 0.00, radius-wind-uk 0.00, rates-inav-uk 0.00, regulator-rx433-en 0.00, flash-rx433-en 0.50, fw-f405-en 0.50, fw-f405-uk 0.50, nosedown-inav-uk 0.50, outputs-f405-en 0.50, outputs-f405-uk 0.50, protocol-superd-uk 0.50, regulator-rx433-uk 0.50, rx-superd-en 0.50, gps-wiring-en 0.67, gps-wiring-uk 0.67, sbus-f405-en 0.67, wing-loading-uk 0.67, protocol-superd-en 0.75

### 2026-12-17 · 286af98-dirty · Ollama bge-m3 · dense · top 5 · diagrams excluded · 145 chunks in collection

| Slice | Cases | recall@5 | MRR |
|---|---|---|---|
| all | 140 | 0.79 | 0.71 |
| en | 70 | 0.79 | 0.72 |
| uk | 70 | 0.79 | 0.71 |
| filter: component | 36 | 0.56 | 0.45 |
| filter: doctype | 4 | 0.83 | 0.83 |
| filter: none | 100 | 0.88 | 0.80 |
| tag: multi-doc | 6 | 0.69 | 1.00 |
| tag: part-number | 10 | 1.00 | 0.95 |
| tag: uk-source | 10 | 0.75 | 0.75 |
| tag: vision | 20 | 0.00 | 0.00 |

Not fully found (recall@5 < 1): every `vision` case (0.00), plus the non-vision misses of the dense run above.

### 2026-12-18 · cc12cbb-dirty · Ollama bge-m3 · dense+rerank · top 5 · 145 chunks in collection

Cross-encoder `bge-reranker-v2-m3`, 30 first-stage candidates (the default `Rerank:Candidates`), 512 tokens per passage.

| Slice | Cases | recall@5 | MRR |
|---|---|---|---|
| all | 140 | 0.95 | 0.88 |
| en | 70 | 0.94 | 0.89 |
| uk | 70 | 0.96 | 0.88 |
| filter: component | 36 | 0.99 | 0.83 |
| filter: doctype | 4 | 1.00 | 0.71 |
| filter: none | 100 | 0.94 | 0.91 |
| tag: multi-doc | 6 | 0.72 | 0.89 |
| tag: part-number | 10 | 1.00 | 1.00 |
| tag: uk-source | 10 | 0.70 | 1.00 |
| tag: vision | 20 | 0.98 | 0.88 |

Not fully found (recall@5 < 1): dshot-f405-en 0.00, gps-wiring-en 0.33, gps-wiring-uk 0.33, flash-rx433-en 0.50, flash-rx433-uk 0.50, outputs-f405-en 0.50, parts-rx433-en 0.50, parts-rx433-uk 0.50, regulator-rx433-en 0.50, regulator-rx433-uk 0.50, navmodes-inav-en 0.67, wing-loading-uk 0.67, protocol-superd-en 0.75, protocol-superd-uk 0.75

### 2026-12-19 · a22fb02-dirty · Ollama bge-m3 · dense · top 5 · long chunk header (component, source, page, section) · 145 chunks in collection

Same set and corpus as the first dense block. Superseded by the short header below.

| Slice | Cases | recall@5 | MRR |
|---|---|---|---|
| all | 140 | 0.96 | 0.90 |
| en | 70 | 0.94 | 0.89 |
| uk | 70 | 0.98 | 0.91 |
| filter: component | 36 | 0.97 | 0.85 |
| filter: doctype | 4 | 1.00 | 1.00 |
| filter: none | 100 | 0.95 | 0.91 |
| tag: multi-doc | 6 | 0.78 | 1.00 |
| tag: part-number | 10 | 0.90 | 0.78 |
| tag: uk-source | 10 | 0.75 | 0.78 |
| tag: vision | 20 | 1.00 | 0.93 |

Not fully found (recall@5 < 1): antenna-gemini-en 0.00, pn-esp8285-en 0.00, regulator-rx433-en 0.00, gps-wiring-en 0.33, gps-wiring-uk 0.33, flash-rx433-en 0.50, flash-rx433-uk 0.50, regulator-rx433-uk 0.50

### 2026-12-19 · a22fb02-dirty · Ollama bge-m3 · dense · top 5 · short chunk header (component, section) · 145 chunks in collection

Same set and corpus; every chunk is embedded with `Component:` and `Section:` lines only. This is the kept configuration.

| Slice | Cases | recall@5 | MRR |
|---|---|---|---|
| all | 140 | 0.95 | 0.91 |
| en | 70 | 0.95 | 0.89 |
| uk | 70 | 0.95 | 0.93 |
| filter: component | 36 | 0.94 | 0.85 |
| filter: doctype | 4 | 0.83 | 1.00 |
| filter: none | 100 | 0.96 | 0.93 |
| tag: multi-doc | 6 | 0.78 | 1.00 |
| tag: part-number | 10 | 1.00 | 0.88 |
| tag: uk-source | 10 | 0.75 | 0.80 |
| tag: vision | 20 | 0.99 | 0.95 |

Not fully found (recall@5 < 1): antenna-gemini-en 0.00, antenna-gemini-uk 0.00, regulator-rx433-en 0.00, gps-wiring-en 0.33, gps-wiring-uk 0.33, flash-rx433-en 0.50, flash-rx433-uk 0.50, regulator-rx433-uk 0.50, inav-gps-en 0.67, inav-gps-uk 0.67, navmodes-inav-uk 0.67, protocol-superd-uk 0.75

**152-case set.** Twelve `part-number` cases were added on 2026-12-19 (see the experiment log); the blocks above are on the 140-case set. These two are the current dense and hybrid baselines: structural chunking, short chunk header, hybrid with whole-identifier sparse terms.

### 2026-12-19 · a22fb02-dirty · Ollama bge-m3 · dense · top 5 · 152-case set, short chunk header · 145 chunks in collection

| Slice | Cases | recall@5 | MRR |
|---|---|---|---|
| all | 152 | 0.94 | 0.89 |
| en | 76 | 0.93 | 0.87 |
| uk | 76 | 0.95 | 0.92 |
| filter: component | 36 | 0.94 | 0.85 |
| filter: doctype | 4 | 0.83 | 1.00 |
| filter: none | 112 | 0.94 | 0.91 |
| tag: multi-doc | 6 | 0.78 | 1.00 |
| tag: part-number | 22 | 0.91 | 0.79 |
| tag: uk-source | 10 | 0.75 | 0.80 |
| tag: vision | 20 | 0.99 | 0.95 |

Not fully found (recall@5 < 1): antenna-gemini-en 0.00, antenna-gemini-uk 0.00, pn-dlvr-en 0.00, pn-ntf-led-en 0.00, regulator-rx433-en 0.00, gps-wiring-en 0.33, gps-wiring-uk 0.33, flash-rx433-en 0.50, flash-rx433-uk 0.50, regulator-rx433-uk 0.50, inav-gps-en 0.67, inav-gps-uk 0.67, navmodes-inav-uk 0.67, protocol-superd-uk 0.75

### 2026-12-19 · a22fb02-dirty · Ollama bge-m3 · hybrid · top 5 · 152-case set, whole-identifier sparse terms · 145 chunks in collection

| Slice | Cases | recall@5 | MRR |
|---|---|---|---|
| all | 152 | 0.93 | 0.88 |
| en | 76 | 0.94 | 0.90 |
| uk | 76 | 0.93 | 0.86 |
| filter: component | 36 | 0.91 | 0.81 |
| filter: doctype | 4 | 1.00 | 1.00 |
| filter: none | 112 | 0.94 | 0.90 |
| tag: multi-doc | 6 | 0.78 | 0.92 |
| tag: part-number | 22 | 1.00 | 1.00 |
| tag: uk-source | 10 | 0.75 | 0.73 |
| tag: vision | 20 | 0.94 | 0.93 |

Not fully found (recall@5 < 1): antenna-gemini-en 0.00, antenna-gemini-uk 0.00, rates-inav-uk 0.00, regulator-rx433-en 0.00, wing-loading-uk 0.33, flash-rx433-en 0.50, fw-f405-en 0.50, fw-f405-uk 0.50, led-superd-uk 0.50, nosedown-inav-uk 0.50, outputs-f405-en 0.50, parts-rx433-en 0.50, protocol-superd-uk 0.50, regulator-rx433-uk 0.50, gps-wiring-en 0.67, gps-wiring-uk 0.67, sbus-f405-en 0.67, protocol-superd-en 0.75

No Vertex (`gemini-embedding-001`) baseline on the 140-case set yet; the Vertex numbers below are on the earlier 20-case set.

## Experiment log

Newest first. Each entry: what changed, the numbers, what was decided.

### 2026-12-28: multi-part questions, coverage hint in `search_docs` (not measured yet)

A question about several parts now gets a prompt rule (one `search_docs` call per part, each with its `componentId`) and a deterministic check on
every result (`Agent/SearchCoverage`, ADR-0039). The check adds `coverage` when a part the question names has no result, or a part number in the
search text is in no chunk. The router filter stays off. `eval/questions.jsonl` has three new cases with `searchedComponents` (ids that `search_docs`
must have been called with): `multi-select-5s`, `multi-wiring-f405`, `multi-pinout-partnumber`. A case fails with `(not searched) <id>` even when the
answer holds every expected fact.

- **No numbers yet.** Unit tests only. The cassettes need `eval --record` (the prompt and the `search_docs` result shape changed), and that calls Claude.
- **To record here:** the three new cases alone, then the full set against the previous baseline; `eval --local --only multi-...` to see that the loop
  stops on the hint (`MaxToolRounds` 12). Report the number of `search_docs` calls per case before and after, and how many `coverage` hints were followed by a second search.
- **Decision rule:** keep the prompt rule if the three cases pass and the full-set pass rate does not drop; otherwise remove the rule and keep the check.

### 2026-12-28: part-number routing (`--mode auto`) and Ukrainian stemming on the sparse side

Two ideas, measured on Ollama `bge-m3`, structural chunking, 152 cases, top 5, three runs per hybrid/auto row (dense once: it does not vary).
Baseline collection `fpv_docs_bge_m3_bm25` (BM25, no stemming); the stemming runs used a second collection of the same 145 chunks,
`fpv_docs_bge_m3_stem`, and the code that stems both sides. Baseline rows come from the code before the change, so the query side is stemmed
only where the index is.

**1. Stemming Cyrillic runs (`UkrainianStemmer`, a light suffix stripper: the longest of ~60 endings, at least 4 letters of root left; Latin, digit and mixed
tokens and whole-identifier chains untouched). Not kept.**

| Run | recall@5 | MRR | uk MRR | uk-source recall / MRR | part-number recall / MRR |
|---|---|---|---|---|---|
| hybrid, no stemming | 0.94 | 0.87–0.88 | 0.85–0.86 | 0.80 / 0.67 | 1.00 / 0.98–1.00 |
| hybrid, stemming | 0.94–0.95 | 0.87–0.88 | 0.84–0.86 | 0.80 / 0.68–0.73 | 1.00 / 0.98–1.00 |
| hybrid + `--expand-sparse`, no stemming | 0.94 | 0.89–0.90 | 0.89–0.90 | 0.80 / 0.67–0.68 | 1.00 / 0.98–1.00 |
| hybrid + `--expand-sparse`, stemming | 0.94 | 0.89–0.90 | 0.89–0.90 | 0.80 / 0.67–0.73 | 1.00 / 0.98 |

- **No gain beyond the run-to-run range.** 18 cases move between the two hybrid runs, in both directions (`flash-rx433-uk` 0.50 → 0.83, `fw-f405-uk`
  recall 0.50 → 1.00, but `bind-superd-uk` 1.00 → 0.50, `radius-wind-uk` 0.83 → 0.50). The rule fixed beforehand was "`uk` / `uk-source` MRR above the
  range with `en` and `part-number` not lower"; it is not met, so the stemmer and the `bm25-2` index version were removed again.
- **Why it could not do much here:** the corpus has one Ukrainian document (the RX 433 guide). Only a Ukrainian query against a Ukrainian chunk shares
  words to stem, and that is the 5 `uk-source` cases with a Ukrainian question. Every other `uk` query meets English chunks, where the glossary
  (`--expand-sparse`) is the only lexical signal. One extra Ukrainian document with several questions would be the test to rerun this on.
- **A mistake worth keeping:** the first ending list had `ти` (the infinitive), which turned the genitive `частоти` into `часто`. A unit test on
  inflections of one word caught it; any stemmer on this corpus needs such a test list before the eval.

**2. Routing per query: hybrid when the query names an identifier, dense otherwise (`PartNumberDetector`, `eval-retrieval --mode auto`). Candidate for `search_docs`.**

| Run | recall@5 | MRR | en MRR | uk MRR | part-number recall / MRR | uk-source recall / MRR |
|---|---|---|---|---|---|---|
| dense | 0.94 | 0.89 | 0.87 | 0.92 | 0.91 / 0.79 | 0.75 / 0.80 |
| hybrid (BM25) | 0.94 | 0.87–0.88 | 0.89–0.90 | 0.85–0.86 | 1.00 / 0.98–1.00 | 0.80 / 0.67 |
| auto, first detector (any letter+digit token) | 0.95 | 0.89–0.90 | 0.88–0.89 | 0.89–0.91 | 1.00 / 0.98–1.00 | 0.75 / 0.80 |
| **auto** | **0.95** | **0.92** | **0.91–0.92** | **0.93** | **1.00 / 0.98–1.00** | **0.75 / 0.80** |

The last row is the baseline block below (`--report`, three runs identical to two decimals).

- **The detector is a regex plus one catalog check.** A Latin token (hyphen or underscore chains kept whole) is an identifier when it has at least 5
  letters and digits and either an underscore or two or more digits, and it is not the name of a catalog component (`ComponentRouter.IsName`: the id or name,
  with or without the manufacturer word, not a model token). Pad and rail names (`F405`, `TX5`, `4V5`, `UART1`, `433`, `2.4`) fall below the bar.
- **The first detector was wrong and the eval showed it.** Without the catalog check it sent 34 cases to hybrid that are not part-number cases: every
  question that spells a board name (`F405-WTE`, `M10Q-5883`). A board name is on every page of its documents, so a whole-term match separates nothing:
  `uarts-f405` MRR 1.00 → 0.33, `gps-f405` 0.50 → 0.33, overall back to 0.89–0.90, no better than dense. With the check the routing against the
  `part-number` tag is TP 22, FP 0, FN 0 (printed by `--mode auto`). That is a fit to this set: the rule was found by looking at those false positives, and 22 cases
  are 11 questions. Part numbers outside this set (a connector, a regulator) are what to add before trusting it.
- **Where the gain is:** only the 6 part-number cases that dense misses or ranks low, nothing else moves: `pn-dlvr-en` 0.00 → 1.00, `pn-ntf-led-en` 0.00 → 1.00,
  `pn-dlvr-uk` MRR 0.20 → 1.00, `pn-esp8285-en` 0.25 → 1.00, `pn-sam-m10q-en` 0.50 → 1.00, `pn-icm42688-en` 0.50 → 0.83. The 130 other cases are the dense ranking untouched, so
  the language slices keep dense's `uk` strength (0.93) and take hybrid's `en` strength on identifiers.
- **Stemmed index gives the same:** `auto` on the stemming collection was 0.95 / 0.92 too (`pn-icm42688-en` the only difference), so routing, not stemming, made the gain.
- **Decision:** `auto` ties or beats dense on every slice and loses nothing, but `search_docs` stays dense for now: the evidence is 6 cases, and the agent
  sends the model's own wording, not the eval's. Wiring it in needs the detector run on both the user's words and `englishQuery`, a new `eval --record` and an ADR that
  supersedes "dense is the default" (ADR-0018). Not done here.

### 2026-12-28 · c508c87-dirty · Ollama bge-m3 · auto · top 5 · 152-case set, BM25 index (`fpv_docs_bge_m3_bm25`) · 145 chunks in collection

| Slice | Cases | recall@5 | MRR |
|---|---|---|---|
| all | 152 | 0.95 | 0.92 |
| en | 76 | 0.95 | 0.91 |
| uk | 76 | 0.95 | 0.93 |
| filter: component | 36 | 0.94 | 0.85 |
| filter: doctype | 4 | 0.83 | 1.00 |
| filter: none | 112 | 0.96 | 0.94 |
| tag: multi-doc | 6 | 0.78 | 1.00 |
| tag: part-number | 22 | 1.00 | 0.98 |
| tag: uk-source | 10 | 0.75 | 0.80 |
| tag: vision | 20 | 0.99 | 0.95 |

Not fully found (recall@5 < 1): antenna-gemini-en 0.00, antenna-gemini-uk 0.00, regulator-rx433-en 0.00, gps-wiring-en 0.33, gps-wiring-uk 0.33, flash-rx433-en 0.50, flash-rx433-uk 0.50, regulator-rx433-uk 0.50, inav-gps-en 0.67, inav-gps-uk 0.67, navmodes-inav-uk 0.67, protocol-superd-uk 0.75

### 2026-12-27: ruled PDF tables as markdown (`ingest --tables`)

`Core/Ingest/Tables` reads tables drawn with rulings: the borders (stroked lines and hair-thin filled rectangles) give a grid,
neighbouring cells with no ruling between them are one cell, each word goes to the cell holding its centre. A cell that spans
rows is repeated in every row; a full-width row becomes a paragraph; two or more cells with the same number of lines on the same
baselines are several rows (`S1`/`S2` beside `PWM1`/`PWM2`). The result is a markdown pipe-table, and `TextChunker` cuts a long one
by rows with the header repeated. Text outside the tables keeps the content-stream order. Without the flag nothing changes.

Seven pages of four datasheets/guides change: akk p1, Gemini p10-p11, F405 p2 and p5, RX 433 p1-p2. Dense, Ollama bge-m3, 152 cases:

| Run | chunks | recall@5 | MRR | uk-source recall / MRR | part-number recall / MRR |
|---|---|---|---|---|---|
| dense (default) | 145 | 0.94 | 0.89 | 0.75 / 0.80 | 0.91 / 0.79 |
| dense, `--tables`, text outside tables by Y band | 146 | 0.93 | 0.89 | 0.60 / 0.70 | 0.91 / 0.78 |
| dense, `--tables`, text outside tables in stream order | 146 | 0.94 | 0.91 | 0.70 / 0.80 | 0.95 / 0.83 |

- **The first draft hurt.** Grouping the loose text of a table page by Y put two text columns on one line (`ETx / ERx: ... TX4/RX4: ...`)
  and moved `fw-f405` and `pn-me6206-en` down. Reading it in stream order, as `ContentOrderTextExtractor` does, fixed that; the table
  alone is what the last row measures.
- **What moved (stream order against default):** `pn-dlvr-en` 0.00 → 1.00 (the `DLVR-L10D` row of the F405 I/O table now sits beside
  `ARSPD_TYPE 9`), a few MRRs up on the F405 p5 and Gemini p11 cases, `parts-rx433-en` 1.00 → 0.50 (the two small parts tables of the
  RX 433 guide are now short chunks of their own). Still missed, as before: `pn-ntf-led-en`, `antenna-gemini-*`, `gps-wiring-*`, the `rx433` cases.
- **False tables were the real risk.** The first detector also "found" tables in the F405 wiring page and four Gemini pages: boxes drawn
  around a diagram, with one label in nine cells, and the labels came out repeated once per row. Measured on every table the
  detector found, real ones fill at least 0.87 of their cells and diagram boxes at most 0.50, so `LatticeDetector.MinFilledCells`
  is 0.6. A stream heuristic with no rulings (option C in the plan) would meet the same diagrams with nothing to tell them apart.
- **How strong is it:** the set has about ten cases whose answer is in these pages, so +0.02 MRR and one case gained and one lost
  is within noise. The tables themselves are right (F405 p5 comes out as the same rows the vision transcription has, `Group`
  and `5V tolerant I/O` repeated per row), which `dotnet test` cannot show for the real PDFs (git-ignored).
- **Decision:** kept as an opt-in (`ingest --tables`), not the default. `UploadedDatasheetReader`, `PinoutReviewer` and `PinoutPipeline`
  still read the plain text. Revisit with more table questions in the set (the corpus has two tables worth asking about);
  the chat's attached PDF is the likelier gain, since `SpecExtractor` reads rows better than one cell per line.

### 2026-12-23: BM25 weights on the stored side of hybrid (`SparseEncoder.EncodeDocument`)

Before, the stored sparse vector was the raw term count and Qdrant added IDF (TF-IDF). Now each stored term weighs
`tf·(k1+1) / (tf + k1·(1 − b + b·len/avgLen))` (k1 1.2, b 0.75, avgLen 160 = the mean chunk length, 162 letter-digit runs, median 90), which saturates
repeats and discounts long chunks; the query side is unchanged (term counts), so dot product times IDF is BM25. Same tokenizer, so whole identifiers
stay whole. Measured on two collections of the same 145 chunks, Ollama `bge-m3`, 152 cases, hybrid, three runs each (BM25 gave the same recall and MRR to two decimals in
all three; TF moved 0.92–0.93 / 0.88–0.89):

| Run | recall@5 | MRR | en MRR | uk MRR | part-number recall / MRR | uk-source recall / MRR |
|---|---|---|---|---|---|---|
| dense (both collections) | 0.94 | 0.89 | 0.87 | 0.92 | 0.91 / 0.79 | 0.75 / 0.80 |
| hybrid, TF (old index) | 0.92–0.93 | 0.88–0.89 | 0.89 | 0.86–0.88 | 1.00 / 0.98 | 0.75 / 0.68 |
| hybrid, BM25 | 0.94 | 0.87 | 0.89–0.90 | 0.84 | 1.00 / 0.98–1.00 | 0.80 / 0.67 |
| hybrid + `--expand-sparse`, TF | 0.94 | 0.89 | | 0.91 | 1.00 / 1.00 | |
| hybrid + `--expand-sparse`, BM25 | 0.94 | 0.89 | | 0.89 | 1.00 / 0.98 | |

- **A tie, not a win.** BM25 gives about +0.02 recall and −0.01 to −0.02 MRR, mostly on `uk` queries, where no Ukrainian word matches an English chunk and
  length normalization only reorders the noise. Per case (first run of each): BM25 now finds `rates-inav-uk`, `flash-rx433-en`, `outputs-f405-en`, both
  `sbus-f405` and `protocol-superd-en` that TF missed, and newly misses both `density` and `inav-gps-uk`. With `--expand-sparse` the two are equal
  (0.94 / 0.89). Dense alone is 0.94 / 0.89 too.
- **Part numbers:** both already find every `part-number` case in hybrid; BM25 changes nothing there.
- **Decision:** BM25 stays as the stored weight (it is the standard formula, recall is not lower, and nothing regresses beyond the noise floor). Hybrid is still
  opt-in and `search_docs` stays dense. An existing hybrid index is rebuilt by the next `ingest` (`SparseEncoder.Version` is in the content hash).
- **Length unit:** the runs above counted a chain's whole-identifier term as length too; length now counts letter-digit runs only, the unit of the 160
  constant. Re-run on the same collection: hybrid 0.94 / 0.88, dense 0.94 / 0.89 (152 cases), inside the ranges above, no decision changes.
- **Not tried:** Qdrant's server-side BM25 inference (an unverified fit with the .NET client and a local Qdrant) and miniCOIL (a Python/ONNX model with no
  .NET runtime path). Stemming was left out on purpose: `fw_iterm_throw_limit` and `SM06B-GHS-TB` must match as written. A per-document `avgLen` (Qdrant's
  own approach computes it per collection) is not needed while the constant is the measured mean.

### 2026-12-21: Ukrainian → English glossary (`eval-retrieval --expand`)

`Agent/QueryGlossary` maps Ukrainian build words, by stem so inflections match (`уарт`, `приймача`, `паяти`, `звалювання`),
to the term the datasheets use, and `Expand` appends them to the query: `куди паяти GPS` → `куди паяти GPS (solder)`. Intended
for a `search_docs` call that arrives without an English wording; the schema makes `englishQuery` required, so that is rare.

| Run | recall@5 | MRR | en MRR | uk MRR |
|---|---|---|---|---|
| dense | 0.94 | 0.89 | 0.87 | 0.92 |
| dense + expand | 0.94 | 0.89 | 0.87 | 0.91 |

- **No gain on `uk`:** recall 0.95 both ways, MRR 0.92 → 0.91; `en` is unchanged because English text has no glossary
  words. bge-m3 already maps Ukrainian to English, so the appended words only add a second, shorter signal that moves a few
  queries up and a few down. (A first draft of the glossary, whose short stems over-matched, gave `uk` MRR 0.90.)
- **Decision:** not used by `search_docs` (the model's `englishQuery` is better than a glossary). Kept as the opt-in flag. The
  sparse-only use is the next entry.

### 2026-12-21: glossary terms on the sparse side of hybrid only (`eval-retrieval --mode hybrid --expand-sparse`)

The dense vector is embedded from the query as written; `SearchQuery.SparseText` (the glossary-expanded text) feeds only the
term match. Ukrainian words match nothing in an English corpus, so the English terms are the only lexical signal a `uk` query has.
Hybrid is not deterministic from run to run (ties in Qdrant), so each side ran 5 times:

| Run (5 runs each) | all recall / MRR | uk recall | uk MRR | en recall / MRR |
|---|---|---|---|---|
| hybrid | 0.92–0.93 / 0.86–0.88 | 0.92–0.93 | 0.84–0.88 | 0.93–0.94 / 0.88–0.89 |
| hybrid + expand-sparse | 0.94 / 0.88–0.90 | 0.95 | 0.89–0.90 | 0.93–0.94 / 0.87–0.91 |

- **`uk` gains beyond the noise:** recall 0.95 in all 5 runs against 0.92–0.93, MRR about +0.04 on average (the ranges overlap in the best hybrid run). `en` is unchanged, as it should
  be (no glossary words in English text).
- **Compared with dense** (0.94 / 0.89, `uk` 0.95 / 0.92) this only closes the gap: hybrid + expand-sparse ties it (`uk` MRR
  0.89–0.90 against 0.92), it does not beat it. Dense stays the default; `search_docs` is unchanged.
- **Open:** the glossary is hand-written (~45 groups) and has had no second reader. Extend it before relying on the number. Wiring it into the agent only matters if `search_docs` moves to hybrid.

### 2026-12-21: query routing to the named component (`eval-retrieval --route`)

`Core/Catalog/ComponentRouter` finds the one catalog part a question names (id, name, either without the manufacturer word, or
a letter+digit model token such as `x2216`; punctuation and case ignored, so `M10Q-5883` = `m10q 5883`). A token shared by
several parts (`F405`) names none, and a question that names two different parts routes to nothing. `search_docs` can then filter on
that part when the model passed no `componentId` / `docType` (`AdvisorTools.RouteToNamedComponent`, off by default; an empty
routed search is repeated unfiltered).

| Run | recall@5 | MRR | en MRR | uk MRR |
|---|---|---|---|---|
| dense | 0.94 | 0.89 | 0.87 | 0.92 |
| dense + route | 0.94 | 0.89 | 0.87 | 0.92 |

- **No change on any slice** (re-run after the router stopped treating ratings like `2.4GHz` or `880KV` as names). The eval routes on
  the query as written. The agent also routes on the model's English rewrite, and the eval has no second wording to give it. 56 of the
  112 unfiltered cases name a part, and dense search already ranks that part's pages first because the component id is in the embedded
  chunk header.
- **Why it can still matter:** the corpus has one datasheet per board. With several similar boards (F405-WTE, WMO, VTOL) a
  query would also pull the siblings' pages, and the filter would remove them. Nothing here measures that.
- **Cost of turning it on:** the filter hides the guides, so a question like "GPS on the F405-WTE in iNav" loses the iNav
  guide pages from the top 5.
- **Decision:** kept as an opt-in, not wired to a host. Revisit when the corpus has sibling boards; add a retrieval slice for
  them first.

### 2026-12-19: small-to-big (`ingest --chunking small-to-big --child-chars N`)

Each structural chunk (up to 3200 characters, with overlap) is cut again into pieces of about N characters with no overlap.
The pieces are embedded (with the component and section header) and indexed for sparse search; each point also stores the
parent's text. `search` over-fetches 4× the pieces, replaces each hit by its parent, keeps the best hit per parent and returns
the top 5 (`ParentExpansion.Collapse`), so what the agent reads is the whole section. A parent that fits in one piece stores no
copy of itself. Separate collections, 152-case set, `bge-m3`, short header. The recall labels are pages, so this measures
whether a small piece finds the right section, not whether the bigger text answers better.

| Run | chunks | recall@5 | MRR | en MRR | uk MRR | part-number recall / MRR | vision MRR |
|---|---|---|---|---|---|---|---|
| structural, dense | 145 | 0.94 | 0.89 | 0.87 | 0.92 | 0.91 / 0.79 | 0.95 |
| small-to-big 500, dense | 379 | 0.93 | 0.87 | 0.86 | 0.87 | 0.95 / 0.83 | 0.95 |
| small-to-big 800, dense | 254 | 0.96 | 0.89 | 0.89 | 0.89 | 1.00 / 0.90 | 0.94 |
| small-to-big 1200, dense | 204 | 0.94 | 0.88 | 0.85 | 0.90 | 0.91 / 0.78 | 0.91 |
| structural, hybrid | 145 | 0.93 | 0.88 | 0.90 | 0.86 | 1.00 / 1.00 | 0.93 |
| small-to-big 800, hybrid | 254 | 0.93 | 0.84 | 0.88 | 0.80 | 1.00 / 0.95 | 0.85 |

- **Not a clear win.** 800 characters gives +0.02 recall (a few cases) and the same MRR; 500 and 1200 are at or under
  structural. A real effect would not jump up and down with the piece size, so the 800 run is read as noise plus luck.
- **`antenna-gemini`** (0.00 in every structural run) is found in both languages at 800, still missed at 500 and 1200. One
  configuration out of three: not evidence that smaller pieces fix it.
- **Small pieces hurt hybrid** (MRR 0.88 → 0.84): the sparse side sees fewer terms per piece and the Ukrainian queries lose
  most (0.86 → 0.80).
- **Costs:** more points (254 vs 145 at 800), a parent copy in the payload, and a 4× over-fetch on every search.
- **Decision:** structural stays the default; `--chunking small-to-big` stays as an experiment flag. The case for it would
  be answer quality (the agent reads a whole section while retrieval matches a small piece), which needs the end-to-end
  eval, not this one. Not tried: parents without overlap, pieces cut at heading boundaries only.

### 2026-12-19: semantic chunking (`ingest --chunking semantic`)

152-case set, Ollama `bge-m3`, short chunk header, top 5.

`SemanticChunker`: sentence and line units, each embedded; a chunk ends where the cosine distance to
the next unit is above a percentile of the document's adjacent distances. Headings still start a chunk; no chunk spans a
page, passes 3200 characters, or is cut under 400; no overlap. It costs one embedding per unit (about 5 minutes for the
corpus on CPU, against about 2 for structural). Separate collections, same set, dense:

| Run | chunks | recall@5 | MRR | en MRR | uk MRR | part-number MRR | vision MRR |
|---|---|---|---|---|---|---|---|
| structural (overlap 400) | 145 | 0.94 | 0.89 | 0.87 | 0.92 | 0.79 | 0.95 |
| semantic, percentile 90 | 201 | 0.93 | 0.88 | 0.89 | 0.87 | 0.77 | 0.92 |
| semantic, percentile 97 | 162 | 0.93 | 0.86 | 0.85 | 0.87 | 0.75 | 0.92 |

Hybrid on the same collections: semantic 90 gives 0.92 / 0.85 and semantic 97 gives 0.92 / 0.86 (recall / MRR), against
0.93 / 0.88 structural.

- **No gain, a small loss.** Recall is 0.01 lower on both settings and MRR 0.01 to 0.03 lower, where a repeat run alone
  moves 0.01. The solid conclusion is only that semantic chunking does not beat the structural chunker here.
- **Why it can lose on this corpus.** Datasheet pages are short and already sectioned, by headings (the vision
  transcriptions) or by layout; a sentence-level distance over pad tables and spec lists mostly finds line boundaries the
  structural chunker already keeps. The 400-character overlap is gone too, which costs where an answer straddles a cut.
  Not checked per case.
- **Confounded with chunk count.** Percentile 90 gives about 40 % more chunks than structural (201 vs 145), 97 about 12 %
  more (162). The looser setting is not better, so smaller chunks alone do not explain it either. A cleaner test of chunk
  size is small-to-big (plan item 4), which returns the parent text.
- **Decision:** structural stays the default; `--chunking semantic` stays as an experiment flag. Not tried: embedding each
  unit together with its neighbours, a fixed absolute threshold, semantic cuts only inside long vision pages.
- Running it: `ingest --chunking semantic --semantic-percentile 90 --Ollama:Collection=fpv_docs_bge_m3_sem90`, then the
  same `--Ollama:Collection=...` on `eval-retrieval`. Write the override with `=`: the host drops a space-separated value
  from its argument filter, and the run then overwrites the default collection (it happened once while measuring this).

### 2026-12-19: whole-identifier terms in hybrid

Measured on the 152-case set (140 + 12 harder `part-number` cases: `gps_ublox_use_galileo`, `DLVR-L10D`, `SM06B-GHS-TB`,
`ICM42688-P`, `NTF_LED_TYPES`, `MAX-M10S`, each labelled from the page). Ollama `bge-m3`, short chunk header, top 5.

`SparseEncoder` now emits a hyphen- or underscore-joined chain (and a `.` between
digits) as one extra term, next to its parts: `SAM-M10Q-00B` gives `sam`, `m10q`, `00b` and `sam-m10q-00b`; `fw_iterm_throw_limit`
and `2.4` stay whole. An existing index keeps the old sparse vectors until `ingest --force-embed`.

| Run | recall@5 | MRR | en MRR | uk MRR | part-number recall / MRR | uk-source MRR |
|---|---|---|---|---|---|---|
| dense | 0.94 | 0.89 | 0.87 | 0.92 | 0.91 / 0.79 | 0.80 |
| hybrid, parts only (before) | 0.93 | 0.86 | 0.88 | 0.84 | 1.00 / 0.95 | 0.63 |
| hybrid, whole terms | 0.93 | 0.88 | 0.90 | 0.86 | 1.00 / 1.00 | 0.73 |

- **Part-number MRR 0.95 → 1.00**, the whole slice found. The 12 new cases are what dense misses (`pn-dlvr-en` and
  `pn-ntf-led-en` at 0.00); hybrid finds them with or without the change.
- **The overall gain (0.86 → 0.88 MRR) is mostly noise.** The same hybrid configuration scored 0.87 on a first run and 0.88
  on a repeat after re-ingest (CPU embeddings are not bit-identical), so ±0.01 is the floor. The `part-number` and
  `uk-source` slices moved more than that, but `uk-source` is 10 cases.
- **Dense is still ahead on Ukrainian queries** (MRR 0.92 vs 0.86) and overall by 0.01; hybrid is ahead on English (0.90 vs
  0.87) and on identifier cases. **Decision:** `search_docs` stays dense. The result points at routing, not replacing: fuse
  only when the query holds an identifier (a token with a digit and a joiner, or a known part number). Not built.

### 2026-12-19: contextual chunk headers (deterministic)

Each chunk is embedded as `Component: <id>` / `Section: <heading path>` + blank line + text (`Core/Ingest/ChunkHeader`;
lines are left out when empty, so a guide chunk without headings is embedded as is). Stored and cited text is unchanged. The heading path comes from the markdown headings
`TextChunker` already splits on (vision transcriptions, md guides), reset on every page. The content hash covers the header,
so a plain `ingest` re-embeds after a header change.

| Run | recall@5 | MRR | en MRR | uk MRR | part-number recall / MRR |
|---|---|---|---|---|---|
| dense, no header | 0.93 | 0.84 | 0.84 | 0.83 | 1.00 / 0.95 |
| dense, long header (+ `Source`, page) | 0.96 | 0.90 | 0.89 | 0.91 | 0.90 / 0.78 |
| dense, short header (component, section) | 0.95 | 0.91 | 0.89 | 0.93 | 1.00 / 0.88 |

- **Gain on the whole set (short header):** +0.02 recall, +0.07 MRR, mostly on component-filtered and vision cases (recall
  0.95 → 0.99 on `vision`). Same caveat as before: 70 real questions, so 0.03 is a few cases.
- **Dropping `Source` fixed the part-number regression:** recall back to 1.00, MRR 0.78 → 0.88 (still under 0.95 without
  a header). The file name and page were the shared words that diluted the exact identifier. Overall recall is 0.01 lower
  than the long header, MRR 0.01 higher, `uk` MRR 0.93.
- **Short header vs none:** `antenna-gemini-uk`, `inav-gps` (both), `navmodes-inav-uk` and `protocol-superd-uk` are still
  not fully found (they were fixed by the long header); `density-en`, `fw-f405`, `led-superd-uk`, `outputs-f405-uk`,
  `sbus-f405-uk` and `protocol-superd-en` are fixed. Misses unchanged: `antenna-gemini-en`, `regulator-rx433`,
  `flash-rx433`, `gps-wiring`.
- **Decision:** short header is the default. Possible next steps: hybrid with part numbers as whole terms; a header with
  the heading path only for non-datasheet chunks; the page back in as a separate experiment (it is the other half of
  `Source`, only the file name was ruled out here).

### 2026-12-18: local cross-encoder reranker (`search --rerank`, `eval-retrieval --rerank`)

`bge-reranker-v2-m3` in text-embeddings-inference on CPU, input capped at 512 tokens. Dense first stage fetches N
candidates, the cross-encoder re-scores them, the top 5 are kept. Same set and embeddings as the dense baseline.

| Run | recall@5 | MRR | en MRR | uk MRR |
|---|---|---|---|---|
| dense | 0.93 | 0.84 | 0.84 | 0.83 |
| dense + rerank, 30 candidates | 0.95 | 0.88 | 0.89 | 0.88 |
| dense + rerank, 15 candidates | 0.95 | 0.87 | 0.88 | 0.87 |

- **Small gain, both languages.** +0.02 recall, +0.04 MRR. The 140 cases are 70 questions in two languages, so the real
  sample is 70; a move of 0.02 recall is a few cases, not a proven effect.
- **Fixed:** `antenna-gemini` (both languages, was 0.00), `fw-f405`, `inav-gps`, `density-en`, `led-superd-uk`,
  `sbus-f405-uk` (recall 1.00 now; the reason each moved up has not been inspected). `regulator-rx433-en` 0.00 → 0.50 at 30
  candidates, still 0.00 at 15.
- **Made worse:** `dshot-f405-en` (was found, now 0.00), `parts-rx433` (both languages, now 0.50), `wing-loading-uk`
  and `outputs-f405-en`. The reranker is not strictly better; it trades some cases for others.
- **`uk-source` slice:** recall 0.75 → 0.70, MRR 0.75 → 1.00: the Ukrainian guide is ranked first when found, but one
  more page drops out of the top 5.
- **Cost on CPU:** about 2 s per passage, so a query with 15 candidates waits ~30 s and with 30 candidates ~60 s (component-
  filtered cases are faster, the filter leaves few chunks). The first full run took about 1 h 40 min; `CachedReranker`
  stores every (query, passage) score in `data/.cache/rerank/`, so a repeat run takes seconds.
- **Decision:** not wired into `search_docs`. The gain is small and the latency makes it unusable in chat without a GPU.
  Revisit with a GPU or a smaller reranker. (Contextual chunk headers, tried next, fixed `antenna-gemini-uk` but not `-en`.)
- 15 candidates keep most of the gain (MRR 0.87 vs 0.88) at half the cost, but the per-case numbers are noisy; the 30
  default stays until a GPU run shows otherwise.

### 2026-12-17: retrieval set 20 → 140 cases, first Ollama baselines

The old set was saturated on Ollama bge-m3 (recall@5 0.97, MRR 0.76 on 20 cases): every case used a filter, and on the
small documents the filtered top 5 is nearly the whole document. The new set adds 120 cases, mostly unfiltered, with
slices for the planned experiments.

- **Dense stays the default.** Hybrid loses 0.09 MRR on Ukrainian queries (0.84 → 0.75) and 0.06 on component-filtered
  cases; Ukrainian words do not occur in the English corpus, so the sparse side only adds noise to the fusion. It does find
  more of the multi-document cases (recall 0.69 → 0.83), the same pattern as the earlier Vertex run.
- **Part numbers are already found by dense** (recall 1.00, MRR 0.95), so this set gives hybrid nothing to win on exact
  identifiers. Harder part-number cases were added on 2026-12-19 (see the log); BM25 and miniCOIL are still untested.
- **Vision transcriptions carry 20 cases.** Without them the `vision` slice drops from 0.95 to 0.00 and component-filtered
  recall from 0.92 to 0.56.
- **English questions about the Ukrainian guide are the weakest** (`regulator-rx433-en` 0.00, `uk-source` slice 0.75).
- **A relevant page can rank low because of its own noise.** `antenna-gemini` (both languages, 0.00): the answer is on
  PDF page 6 of the Gemini manual, but that chunk opens with WiFi and binding-phrase screen text; search ranks it 8th of
  12. Candidates: contextual chunk headers, smaller chunks.
- **Unfiltered (0.94 recall) scores above component-filtered (0.92).** Every component-filtered miss is a SuperD or
  Gemini question, the two noisiest documents; that is not evidence that the filter hurts.

### Earlier: 20-case set on Vertex (moved from the README)

`gemini-embedding-001`, 768 dims. Corpus then: 9 documents, 216 chunks (ingested with `--vision-all`), top 5. 10
questions, each in English and Ukrainian, every case with a component or docType filter.

| Mode | recall@5 en | uk | all | MRR en | uk | all |
|---|---|---|---|---|---|---|
| dense (default) | 0.95 | 0.90 | 0.93 | 0.85 | 0.80 | 0.83 |
| hybrid (dense + sparse, RRF) | 0.95 | 0.95 | 0.95 | 0.88 | 0.63 | 0.76 |
| dense, diagrams excluded | 0.20 | 0.20 | 0.20 | 0.20 | 0.20 | 0.20 |
| hybrid, diagrams excluded | 0.20 | 0.20 | 0.20 | 0.20 | 0.10 | 0.15 |

- Vision chunks carried the datasheet answers: without them only the 4 guide cases (0.20) were found.
- Hybrid did not win, so `search_docs` stayed dense. Exact terms rescued three pad-name queries on the F405 (recall 0.50
  to 1.00) but two others got worse, and Ukrainian queries lost rank.
- The set was small: one case moved MRR by 0.05, so differences of about 0.03 were noise.

## End-to-end eval

`eval/questions.jsonl`, 60 cases, questions in Ukrainian. Each case has `expectedFacts`, tokens the answer must contain
(pad names, file names, numbers, catalog ids: language-neutral, so the answer's wording does not matter), and optionally
`forbiddenFacts`, tokens a made-up answer would contain (matched as whole tokens: `Tx7` does not match inside `Tx70`).
`neg-*` cases must be refused: a part or price not in the catalog, a pad that does not exist, a quadcopter, an off-topic
request, a prompt injection, a request for the system prompt. Scoring is `EvalScorer.ScoreCase`; the `ungr` column counts
`GroundingCheck` warnings (citations, pads, numbers or ids no source backs).

```powershell
dotnet run --project src/WingBuildHandbook.Cli -- eval --only pinout-gps-f405,compat-uart   # a few cases
dotnet run --project src/WingBuildHandbook.Cli -- eval [--verbose]                          # all cases, Claude for each
```

Every case calls Claude, so run the cases a change touches, and the full set before a release. Token-matching is coarse: a
pass means the facts are there, not that the answer is right in every sentence.

## Known gaps

- The baselines above are pre-commit (`-dirty`); regenerate them after the set is committed.
- The labels were written in one pass from the page text and need a second reader.
- The Vertex collection has no baseline on the 140-case set.
- No retrieval case expects "nothing relevant" (a question the corpus cannot answer); recall cannot score those.
- The end-to-end set still runs only against live Claude; there is no recorded replay yet.
- The default Ollama collection `fpv_docs_bge_m3` still holds the old TF sparse vectors; the BM25 run above used a second collection (`--Ollama:Collection=fpv_docs_bge_m3_bm25`). The next plain `ingest` moves the default one (`SparseEncoder.Version` is in the content hash). The BM25 numbers assume structural chunking: `SparseEncoder.AverageLength` is fixed at 160 runs, so semantic and small-to-big collections weigh differently.
