# ADR-0026: An attached PDF lives in the conversation only

**Date**: 2026-12-01
**Recorded**: 2026-12-25 (retrospective)
**Status**: accepted
**Deciders**: Project owner, with Claude

## Context

A user wants to attach a datasheet of their own flight stack in the web chat and ask whether it fits a flying wing. The
catalog is hand-curated and human-verified, and the vector index holds only the project's own corpus. Extraction from an
arbitrary PDF is a model call over text the project did not write, so its result is unverified. The verdict still has to
come from the deterministic rules, not from the model's reading of the PDF.

## Decision

The text of the attached PDF is read in code (PdfPig, vision for image-only pages), a model extracts components from it, and
the deterministic `CompatibilityChecker` judges them. The components live in a per-conversation overlay in the scoped
`AdvisorTools` (ids `upload-<name>-<type>`). Nothing is written to the catalog or to Qdrant. The feature is web chat only,
and a new `Platform` enum (`Unspecified`, `FlyingWing`, `Plane`) lets the rules check fixed-wing platform fit.

## Alternatives Considered

### Alternative 1: Session overlay plus a "save to catalog" button
- **Pros**: an extracted part could be reused in later conversations.
- **Cons**: about half a day more work, and a write path from unverified extraction to the catalog.
- **Why not**: postponed. The overlay is the base for it, and nothing prevents adding it later.

### Alternative 2: Write straight to the catalog and Qdrant
- **Pros**: the uploaded part becomes searchable for everyone.
- **Cons**: unverified, model-extracted data lands next to verified data.
- **Why not**: the risk of polluting the catalog with unchecked values.

### Alternative 3: Send the PDF to Claude as a document block
- **Pros**: no extraction code.
- **Cons**: the verdict comes from the model's judgement without the rules, and every following turn pays again for the whole PDF in the prompt.
- **Why not**: it breaks the rule that code decides ([ADR-0003](0003-agentic-rag-over-typed-catalog.md)) and costs more per turn.

## Consequences

### Positive
- An upload cannot change what any other conversation or the catalog says.
- Verdicts use the same rules and the same `Unknown` handling as catalog parts.

### Negative
- A part has to be attached again in a new conversation (the extraction answer is cached, so that costs nothing; see [ADR-0024](0024-content-keyed-disk-caches.md)).
- No CLI `/attach` and no eval case with an attachment yet.

### Risks
- The document is hostile input. See [ADR-0027](0027-attached-pdf-is-untrusted.md).
- Limits: 20 MB, 40 pages (counted before any text is read), 12 vision pages.

**Revisit if**: an extraction result is ever persisted, or the CLI needs attachments.

## Related

- Commits: 2ecb2a2 (PDF upload and platform rules)
- Code: `src/WingBuildHandbook.Core/Agent/UploadedDatasheetReader.cs`, `AdvisorTools.AddUploaded`, `src/WingBuildHandbook.Domain/Compatibility/CompatibilityIssue.cs` (`Platform`)
- Docs: ARCHITECTURE.md "Attached PDF (web chat only)"; [ADR-0027](0027-attached-pdf-is-untrusted.md), [ADR-0016](0016-blazor-server-web-ui.md)
