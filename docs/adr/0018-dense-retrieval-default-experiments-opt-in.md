# ADR-0018: Dense retrieval is the default; experiments that do not win stay opt-in

**Date**: 2026-11-25 (re-tested 2026-12-17 to 2026-12-23)
**Recorded**: 2026-12-25 (retrospective)
**Status**: accepted
**Deciders**: Project owner, with Claude

## Context

Hybrid search (dense plus a sparse term vector, fused with RRF) was built on 2026-11-25 and measured on a 20-case set: it lost rank on Ukrainian queries because Ukrainian words never occur in an English corpus.
Later the set grew to 152 cases (ADR-0031) and more ideas came in: a cross-encoder reranker, semantic and small-to-big chunking, routing to the named component, a Ukrainian-to-English glossary, BM25 weights.
Each one is cheap to build and easy to believe in; none had a number behind it. All results are in `EVALS.md`.

## Decision

`search_docs` uses dense search only. Every other retrieval idea stays in the code behind a flag (`--mode hybrid`, `--rerank`, `--chunking semantic|small-to-big`, `--route`, `--expand`, `--expand-sparse`) so it can be measured again on a bigger corpus. A default changes only when `EVALS.md` shows a gain beyond the noise floor (about 0.02 overall), and the run is recorded there whether it won or not. The one idea that did win, the contextual chunk header, is on by default (ADR-0032).

## Alternatives Considered

### Alternative 1: Hybrid search (dense + BM25-weighted sparse, RRF)
- **Pros**: finds exact identifiers; on the 152-case set the `part-number` slice reaches recall 1.00 and MRR 1.00 once whole identifiers are indexed as one term.
- **Cons**: overall 0.93 recall / 0.88 MRR against dense 0.94 / 0.89; Ukrainian MRR 0.86 against 0.92. Stored BM25 weights (2026-12-23) were a tie, not a win. Hybrid is not deterministic between runs, so each side needs several runs.
- **Why not**: no overall gain, and it hurts the language most users write in. It stays as opt-in code. An audit proposed deleting it; the owner kept it because part numbers are the one place it helps.

### Alternative 2: Local cross-encoder reranker (`Rerank.Tei`)
- **Pros**: +0.02 recall and +0.04 MRR on the 140-case set (0.93 / 0.84 to 0.95 / 0.88 at 30 candidates).
- **Cons**: it trades some cases for others, and costs about 30 to 60 seconds per query on CPU.
- **Why not**: the gain is small and the latency makes chat unusable without a GPU.

### Alternative 3: Semantic chunking and small-to-big chunking
- **Pros**: smaller or better-cut units might rank better.
- **Cons**: semantic chunking scored 0.93 / 0.88 and 0.93 / 0.86 against structural 0.94 / 0.89. Small-to-big at 500, 800 and 1200 characters gave MRR 0.87, 0.89 and 0.88, which jumps with the size and is read as noise.
- **Why not**: no clear win. Small-to-big needs the end-to-end eval to show whether reading the whole parent section improves answers.

### Alternative 4: Component routing and the uk-to-en glossary
- **Pros**: automatic filter by the part a question names; English terms for Ukrainian queries.
- **Cons**: routing changed no slice (the component id is already in the chunk header, ADR-0032) and a filter hides the guides. The glossary lowered Ukrainian MRR slightly as a dense expansion (0.92 to 0.91) and only tied dense when used on the sparse side.
- **Why not**: the model's own `englishQuery` is better than a glossary (ADR-0022), and routing matters only with sibling boards in the corpus.

### Alternative 5: Per-query routing between dense and hybrid (`--mode auto`)
- **Pros**: hybrid only where it helps, for queries that hold an identifier.
- **Cons**: the ceiling is small (a session estimate of about +0.03 MRR, not recorded in `EVALS.md`), and tokens such as `TX5`, `4V5` or `UART2` look like part numbers. Twelve of the 22 `part-number` cases were added as deliberately harder identifier cases, which dense tends to miss, so that slice favours hybrid.
- **Why not**: deferred, not built. It would be wired only if MRR beats the noise in repeated runs without lowering Ukrainian results.

## Consequences

### Positive
- The default does not move on a hunch, and each idea can be re-run with one flag.
- Failed experiments are documented, so nobody repeats them blindly.

### Negative
- Code for unused paths is maintained: `SparseEncoder`, `SemanticChunker`, `ParentExpansion`, `Rerank.Tei`, `ComponentRouter`, `QueryGlossary`.
- `QdrantDocStore` always fetches four times the hits and collapses them, even for collections with no parent text.

### Risks
- The set has 76 real questions in two languages, labelled in one pass. A single case moves a slice by a lot; small slices must be read case by case.

**Revisit if**: the corpus gains sibling boards, a retrieval set appears where dense fails, or a GPU makes the reranker usable.

## Related

- Commits: 87fb9a9, f696f1d (hybrid, 2026-11-25), a22fb02 (140-case set, reranker), 6892e67 (whole-identifier terms), 88759e3 (semantic and small-to-big), 5647eec (routing, glossary), 94dfd12 (BM25 weights)
- Code: `src/WingBuildHandbook.Core/VectorStore/SparseEncoder.cs`, `src/WingBuildHandbook.Infrastructure/VectorStore/QdrantDocStore.cs`, `src/WingBuildHandbook.Rerank.Tei/`, `src/WingBuildHandbook.Core/Catalog/ComponentRouter.cs`
- Docs: `EVALS.md` (experiment log), `ARCHITECTURE.md` ("Opt-in retrieval pieces"), [0022-english-query-for-search-docs.md](0022-english-query-for-search-docs.md), [0031-labelled-retrieval-set-first.md](0031-labelled-retrieval-set-first.md), [0032-short-contextual-chunk-header.md](0032-short-contextual-chunk-header.md)
