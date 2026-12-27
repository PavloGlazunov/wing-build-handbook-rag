# ADR-0009: Diagram pages are transcribed with Claude vision at ingest

**Date**: 2026-11-25
**Recorded**: 2026-12-25 (retrospective)
**Status**: accepted
**Deciders**: Project owner, with Claude

## Context

Datasheet pages with pinout diagrams are images: a text extractor returns almost nothing, yet these pages hold the pad names,
UART groups and voltages that the wiring questions depend on. A review of the first draft plan raised the gap before any code was written.

## Decision

A PDF page with fewer than 50 non-whitespace characters is rendered to an image (PDFtoImage) and described by Claude vision.
The transcription becomes a chunk of type `Diagram`. Each description is cached on disk by the SHA-256 of the file's bytes plus the page number,
so it is paid for once. `--vision-all` forces vision on every datasheet page; it is scoped to datasheets because some guide pages
passed the 50-character threshold by accident.

## Alternatives Considered

### Alternative 1: Text only, pinouts written by hand into markdown
- **Pros**: no vision cost, no new moving part.
- **Cons**: each new board needs manual transcription.
- **Why not**: pinouts are the core of the use case. The retrieval evidence agrees: on the first 20-case set, recall@5 was 0.93 with diagram chunks and 0.20 without them.

## Consequences

### Positive
- Pinout diagrams become searchable text, and the pad extractor can read them (ADR-0013).
- A cache keyed by content means re-ingest and moving the repository cost nothing.

### Negative
- The first ingest of a datasheet calls the model; a transcription can misread small silkscreen labels.

### Risks
- A wrong transcription would give a wrong pad; pinouts carry a `verified` flag, set only by a person after comparing with the datasheet.

**Revisit if**: a text extractor starts to return usable diagram labels, or vision cost becomes a problem on a larger corpus.

## Related

- Commits: 2ac4948 (client factory and vision diagram describer), a7dd5ff (scope `--vision-all` to datasheets), 6d2436e (ignore drive-letter case in the cache key), 6a4247d (retrieval ablation with and without diagrams)
- Code: `src/WingBuildHandbook.Core/Ingest/DiagramDescriber.cs`, `PdfPageRenderer.cs`, `DocType.cs`
- Docs: EVALS.md, section "Earlier: 20-case set on Vertex"; [0013-deterministic-wiring-planner.md](0013-deterministic-wiring-planner.md), [0024-content-keyed-disk-caches.md](0024-content-keyed-disk-caches.md)
