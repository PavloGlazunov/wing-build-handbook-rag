# ADR-0007: Hand-collected corpus; vendor PDFs stay out of git

**Date**: 2026-11-25
**Recorded**: 2026-12-25 (retrospective; the copyright reasoning was restated on 2026-12-18)
**Status**: accepted
**Deciders**: Project owner, with Claude

## Context

The corpus is manufacturer datasheets and manuals plus a few setup guides. Manufacturer PDFs are the vendors' documents, so
publishing them in a public repository is a copyright problem. The facts in them (voltages, pad names) are not protected, and the
project writes its own structure around those facts. Scraping vendor sites and wikis would bring HTML noise and break easily.

## Decision

Datasheets and guides are collected by hand into `data/datasheets/<component>/` and `data/guides/`; the folder name is the catalog id.
`data/**/*.pdf` is git-ignored, and `data/sources.md` lists each file and where to download it. Catalog JSON, which holds facts in the
project's own structure, and the project's own guides (markdown) are committed. Catalog entries are filled only from official
manufacturer pages, with `verified` false, and a value the source does not state stays null.

## Alternatives Considered

### Alternative 1: Scrape manufacturer sites and wikis
- **Cons**: brittle, a lot of HTML noise, more work.
- **Why not**: also an explicit non-goal in the design spec.

### Alternative 2: Structured JSON only, or a hybrid of JSON and documents
- **Why not**: the hybrid was adopted, but as a design decision of its own (ADR-0003, ADR-0008); this ADR only covers where the files come from.

## Consequences

### Positive
- No redistribution of vendor documents; a reader can still rebuild the corpus from `data/sources.md`.

### Negative
- Retrieval evaluation cannot be reproduced without the same PDFs. The download URL column in `data/sources.md` is still empty for most files, so this is only partly solved.
- Adding a part is manual work.

### Risks
- A catalog value copied from memory would be wrong; the rule is to leave it null and let a rule answer `Unknown`.

**Revisit if**: a vendor licence allows redistribution, or the corpus needs a scripted download.

## Related

- Commits: efe6479 (CI and document corpus sources), e765286 (catalog entries extracted from the datasheets)
- Code: `.gitignore` (`data/**/*.pdf`), `data/sources.md`, `src/WingBuildHandbook.Core/Ingest/DataLayout.cs`
- Docs: [0008-catalog-from-structured-outputs.md](0008-catalog-from-structured-outputs.md), [0003-agentic-rag-over-typed-catalog.md](0003-agentic-rag-over-typed-catalog.md)
