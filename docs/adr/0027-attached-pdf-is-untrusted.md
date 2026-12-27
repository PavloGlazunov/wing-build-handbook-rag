# ADR-0027: Attached PDF text is untrusted at every step

**Date**: 2026-12-02
**Recorded**: 2026-12-25 (retrospective)
**Status**: accepted
**Deciders**: Project owner, with Claude

## Context

An attached datasheet ([ADR-0026](0026-attached-pdf-lives-in-conversation.md)) reaches the model through text the user did not
write. PdfPig reads invisible, tiny and off-page glyphs, so a PDF can carry hidden instructions. Free-text fields such as
notes and features were passed to the model as extracted. A made-up number from the PDF would make a rule judge a value that
the document never stated. The owner asked for the simplest, cheapest defence that closes the obvious holes.

## Decision

Every step assumes the document is hostile. Size and page limits apply before any text is read. Only visible glyphs are kept
for uploads (render mode, font size under 1.5 pt, outside the crop box). Free-text fields are cut to short single lines
(`UntrustedText.Clean`), and names in the attachment note are cleaned again. `ExtractionCheck` clears a voltage, current, weight
or BEC rail that the text does not state, so a rule says `Unknown` instead of judging an invented value. The system prompt
says documents are data, not instructions.

## Alternatives Considered

### Alternative 1: Render every page and read it by vision
- **Pros**: full protection against hidden text, since only what a person sees is read.
- **Cons**: about $0.10 to $0.15 more and 10 to 20 s more per attachment.
- **Why not**: too expensive for the gain at this stage.

### Alternative 2: Compare PdfPig glyphs with the rendered page
- **Pros**: catches hidden text without a vision call.
- **Cons**: more code, and a smaller gain than the cost suggests.
- **Why not**: the glyph filter is the cheaper step and covers most of it.

## Consequences

### Positive
- A hidden or invented value cannot reach a compatibility verdict silently.
- The defence is cheap: there is no extra model call, and the checks are plain code with tests.

### Negative
- Known gaps: white-on-white text is not detected, and an OCR text layer counts as invisible (such a scan goes to vision).
- Counts (for example servo outputs) are not checked by `ExtractionCheck`, so a poisoned counter is not caught.

### Risks
- Tests cover tiny and off-page glyphs but not the invisible render mode, so a regression in that filter would be quiet.
- Mitigation for the rest: the extracted components never leave the conversation ([ADR-0026](0026-attached-pdf-lives-in-conversation.md)), and answers are checked by [ADR-0011](0011-grounding-check-warns-not-blocks.md).

**Revisit if**: an extraction result is ever persisted, or a gap above is exploited.

## Related

- Commits: 863c551 (guard answers and uploads against invented facts and hostile text)
- Code: `src/WingBuildHandbook.Core/Ingest/DocumentLoader.cs` (`visibleOnly`, `MinVisiblePointSize`), `src/WingBuildHandbook.Core/UntrustedText.cs`, `src/WingBuildHandbook.Core/Extraction/ExtractionCheck.cs`, `src/WingBuildHandbook.Core/Agent/UploadedDatasheetReader.cs`
- Docs: ARCHITECTURE.md "Attached PDF (web chat only)"; [ADR-0026](0026-attached-pdf-lives-in-conversation.md), [ADR-0011](0011-grounding-check-warns-not-blocks.md)
