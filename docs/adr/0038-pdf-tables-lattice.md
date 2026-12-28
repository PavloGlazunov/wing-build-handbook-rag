# ADR-0038: Ruled PDF tables are read as markdown by a lattice detector, opt-in

**Date**: 2026-12-27
**Status**: accepted
**Deciders**: Project owner, with Claude

## Context

`DocumentLoader` reads a PDF page with PdfPig's content-order extractor, which writes one table cell per line. A row such as
`S9 | PWM9 GPIO58 | TIM12_CH1 | NO DMA | Gourp4` reaches the index as five separate lines, and a chunk boundary can fall between them. The index
is built without `--vision-all` (it costs money), so these pages are not transcribed. The corpus has few tables that matter: the F405-WTE I/O
mapping (page 5, 62 grid rows with merged cells), the Gemini specification table, and two tables in the VTX manual. Every one of them is drawn with
borders. Pinout diagrams on the neighbouring pages are also drawn with lines and boxes.

## Decision

`Core/Ingest/Tables` finds tables from their rulings. `LatticeDetector` takes lines and words as plain numbers, builds the grid from the line positions, merges
cells that have no ruling between them, and puts each word in the cell holding its centre. `PdfRulings` is the only code that touches PdfPig. `MarkdownTable`
writes the pipe-table. `DocumentLoader.Load(..., tables: true)` and `ingest --tables` turn it on; text outside the tables keeps the content-stream order, and
`TextChunker` cuts a long table by rows with the header repeated. A ruled box with fewer than 60 % of its cells filled is a drawing and is dropped.
A page falls back to plain text when it has more than 4000 rulings or a grid of more than 10000 cells, or when a merged cell is not a rectangle,
because none of those fit a grid of rows and columns. A table drawn inside another ruled box keeps its words; the outer box gets the rest.
`ingest --tables` is refused with `--chunking semantic`, which cuts at sentence ends and would separate rows from the header.
Without the flag nothing changes.

## Alternatives Considered

### Alternative 1: The `Tabula` NuGet package
- **Pros**: a lattice and a stream algorithm, ready to use.
- **Cons**: a new dependency pinned to a PdfPig version; it reads the page itself, so hidden-glyph filtering (`visibleOnly`) would not reach it.
- **Why not**: the lattice part is about 200 lines here, and the untrusted-PDF path must keep control of which glyphs are read.

### Alternative 2: A stream heuristic on word positions
- **Pros**: also finds tables with no borders.
- **Cons**: aligned pad labels on a pinout diagram look like a table; cells with several lines fall apart.
- **Why not**: no cheap signal separates a diagram from a table when both are labels on a grid. Rulings plus a fill ratio do.

### Alternative 3: Vision for every table page
- **Pros**: already built (`--vision-all`); the F405 transcription is good.
- **Cons**: one paid call per page, and a transcription is a model's reading, not the text layer.
- **Why not**: the text layer already holds the exact words; only their layout is lost.

## Consequences

### Positive
- A row stays in one chunk and one line, with its merged cells (`Group1`, `5V tolerant I/O`) repeated per row. No model call, no network.
- The detector is tested with coordinates and with small synthetic PDFs. The real PDFs are git-ignored, so the run on them is logged in [EVALS.md](../../EVALS.md).

### Negative
- Only ruled tables. A table with no borders is read as before.
- Splitting one grid row into several rows is a heuristic: two cells that wrap to the same number of lines on the same baselines are split, which is
  wrong for two paragraphs that happen to wrap alike.
- The first row of a table is always the header. A table that continues from the previous page has no header on the new page, so its first data row is
  written as the column names and repeated at the top of every piece of that table. Chunks never span pages, so the loader cannot borrow the header.
- A page with a detected table is read by a word-stream pass (`StreamLines`) instead of `ContentOrderTextExtractor`: a word starts a new line when it is not
  on the same baseline, sits left of the previous word, or is more than twice its height away. A wide-gap layout can break differently from the default path.
- Repeating merged cells makes rows longer: F405 page 5 goes from about 3.5 KB to 6.3 KB.
- The retrieval gain is small. Dense, 152 cases: recall 0.94 both ways, MRR 0.89 to 0.91, one case gained and one lost.

### Risks
- A diagram that is mostly filled boxes is read as a table. The 0.6 threshold comes from the four PDFs here (real tables at least 0.87, diagram boxes at most
  0.50), so a new datasheet style can cross it; `EVALS.md` has the numbers to compare.
- The chat's attached PDF, `PinoutExtractor` and `PinoutReviewer` still read plain text. Turning it on there changes what the model sees and needs its own run.

**Revisit if**: the retrieval set gets more table questions and the gain holds, a datasheet with borderless tables turns up, or attached-PDF extraction reads rows better with it.

## Related

- Commits: none yet (local change)
- Code: `src/WingBuildHandbook.Core/Ingest/Tables/`, `src/WingBuildHandbook.Core/Ingest/DocumentLoader.cs`, `src/WingBuildHandbook.Core/Ingest/TextChunker.cs`
- Docs: ARCHITECTURE.md "Ingest"; EVALS.md "ruled PDF tables as markdown"; [ADR-0007](0007-hand-collected-corpus-pdfs-not-in-git.md), [ADR-0031](0031-labelled-retrieval-set-first.md), [ADR-0032](0032-short-contextual-chunk-header.md)
