# ADR-0022: `search_docs` embeds an English query the model writes

**Date**: 2026-11-30 (first form 2026-11-25)
**Recorded**: 2026-12-25 (retrospective)
**Status**: accepted
**Deciders**: Project owner, with Claude

## Context

Users ask in Ukrainian; the corpus (datasheets and guides) is English.
In an early live check the same search scored noticeably higher in English than in Ukrainian, so the model is asked to translate a question into datasheet terms ("GPS UART pads wiring") before searching.
The first fix (2026-11-25) was a sentence in the system prompt telling the model to write search queries in English. A prompt sentence can be ignored, and a strict tool schema (ADR-0010) can make the field mandatory.

## Decision

`search_docs` takes two required arguments: `query`, the question in the user's words, and `englishQuery`, the same search in English with datasheet terms. Only `englishQuery` is embedded and used for sparse terms. If a search finds nothing, the system prompt tells the model to retry once with broader or different terms in `englishQuery`. The answer stays in the user's language.

## Alternatives Considered

### Alternative 1: A system-prompt instruction only
- **Pros**: no schema change.
- **Cons**: the model can skip it, and nothing checks it.
- **Why not**: it was the first version (2026-11-25) and was replaced by the schema field, which makes the English text part of every call.

### Alternative 2: Measure first, then decide
- **Pros**: the assistant recommended it.
- **Cons**: it delays a cheap change.
- **Why not**: the owner chose to add the field right away. Retrieval was measured per language afterwards (ADR-0031).

### Alternative 3: A Ukrainian-to-English glossary expanding the query in code
- **Pros**: deterministic; needs no model.
- **Cons**: hand-written, about 45 term groups; as a dense expansion it did not improve Ukrainian queries (MRR 0.92 to 0.91) and as a sparse-only expansion it only tied dense.
- **Why not**: the model's own `englishQuery` is better than a glossary. The glossary stays as an opt-in flag (ADR-0018).

## Consequences

### Positive
- Retrieval quality no longer depends on a multilingual embedding bridging Ukrainian and English.
- Both texts are in the tool call, so a trace shows what the user asked and what was searched.

### Negative
- Every search call is longer, and the quality of the translation is the model's.
- Every client of the tool schema must send both fields, including the MCP server, which exposes the same schema.

### Risks
- If the model writes a poor English query, retrieval suffers silently. The one-retry rule and the end-to-end eval cases in Ukrainian are the guard.

**Revisit if**: an embedding model or a glossary shows a gain over `englishQuery` on the Ukrainian slice in `EVALS.md`.

## Related

- Commits: d1236e1 (prompt instruction), cc212e7 (`englishQuery` field), 5647eec (glossary as opt-in)
- Code: `src/WingBuildHandbook.Core/Agent/ToolSchemas.cs`, `src/WingBuildHandbook.Core/Agent/AdvisorTools.cs`, `src/WingBuildHandbook.Core/Agent/SystemPrompt.cs`
- Docs: `EVALS.md` (glossary entries), [0010-strict-tool-schemas-16-nullable-budget.md](0010-strict-tool-schemas-16-nullable-budget.md), [0018-dense-retrieval-default-experiments-opt-in.md](0018-dense-retrieval-default-experiments-opt-in.md), [0031-labelled-retrieval-set-first.md](0031-labelled-retrieval-set-first.md)
