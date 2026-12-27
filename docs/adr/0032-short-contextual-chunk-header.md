# ADR-0032: A short contextual chunk header, applied only to the embedded text

**Date**: 2026-12-19
**Recorded**: 2026-12-25 (retrospective)
**Status**: accepted
**Deciders**: Project owner, with Claude

## Context

A chunk such as a bare "TX2 RX2 4V5" paragraph does not say which board or section it belongs to, so its embedding is
generic. Prepending a few deterministic lines before embedding is a cheap form of contextual retrieval and needs no model
call. Two header shapes were measured on the 140-case set with Ollama `bge-m3`, dense search, top 5 (the baseline without a header scored 0.93 recall and 0.84 MRR).

## Decision

The text sent for embedding is `Component: <id>`, `Section: <heading path>`, a blank line, then the chunk. A line is left out when
it is empty. The heading path comes from the markdown headings the chunker already splits on and resets on each page. The
stored and cited text stays the raw chunk. The content hash covers the header, so a header change re-embeds on the next
`ingest` without `--force-embed`.

## Alternatives Considered

### Alternative 1: Long header with file name and page
- **Pros**: the best overall scores, 0.96 recall and 0.90 MRR.
- **Cons**: part-number recall fell to 0.90 and MRR to 0.78, against 1.00 and 0.88 for the short header.
- **Why not**: the file name and page are words every chunk of a document shares, and they dilute an exact identifier in the vector.

### Alternative 2: No header
- **Pros**: simplest.
- **Cons**: 0.93 recall, 0.84 MRR; the short header adds about 0.02 recall and 0.07 MRR, mostly on component-filtered and vision cases.
- **Why not**: the gain is measured, though small on a 70-question sample.

## Consequences

### Positive
- No model call, no new dependency, deterministic and unit-testable.
- Part numbers keep their recall (1.00) while the rest improves.

### Negative
- Four cases that the long header fixed are still not fully found with the short one.
- Whether the page number alone, as its own line, helps was not tested (only the file name was ruled out).

### Risks
- Results are on 70 real questions: 0.03 is a few cases. The numbers are read with that caveat in `EVALS.md`.

**Revisit if**: an experiment with the page number as its own header line shows a gain, or the corpus changes shape (then re-measure).

## Related

- Commits: 6892e67 (contextual chunk headers)
- Code: `src/WingBuildHandbook.Core/Ingest/ChunkHeader.cs`, `IngestPipeline.ContentHash`
- Docs: EVALS.md "contextual chunk headers"; ARCHITECTURE.md (Ingest); [ADR-0018](0018-dense-retrieval-default-experiments-opt-in.md), [ADR-0031](0031-labelled-retrieval-set-first.md)
