# ADR-0036: The pinout review page is a Development-only tool that writes one flag

**Date**: 2026-12-23
**Recorded**: 2026-12-25 (retrospective), revised 2026-12-27 after checking its claims against the code
**Status**: accepted
**Deciders**: Project owner, with Claude

## Context

A pinout is extracted by a model and a person must check it against the datasheet before `verified` is set
([ADR-0013](0013-deterministic-wiring-planner.md)). Without that, a wiring plan guarantees nothing, and the check was the bottleneck: it meant opening a PDF
next to a JSON file. The page needs to show the extracted pads beside the datasheet page, and the person's check results in
one change to a catalog file. A web page that writes files must not become an editor or a route to arbitrary paths.

## Decision

A Blazor page `/review` shows the pads next to the datasheet page. The logic is in Core (`PinoutReviewer`, no model call),
which reads the catalog file itself rather than a loaded `CatalogStore`, so it shows what is on disk. Pages come from the
vision cache or the text layer. The page image is served by a minimal-API endpoint, because an `<img>` needs plain HTTP.
The PDF is found only among the component's own documents, never from a path in the request. The only write is
`pinout.verified`; the file is otherwise rewritten as it was. A version of the pads travels with the page, and if the pads changed on disk since
(`extract-pinouts --force`, a manual edit) the write returns `Stale` and nothing is saved. The page and the endpoint exist
only when the environment is Development, and "Mark verified" is enabled after a "compared every pad" checkbox.

## Alternatives Considered

### Alternative 1: Edit pads on the page
- **Pros**: fixes could be made in place.
- **Cons**: a general editor for catalog JSON, with validation to match.
- **Why not**: an editor would blur what `verified` means. The flag says a person compared the pads with the datasheet. If the same screen could change a pad and then set the flag, it would no longer vouch for what the model extracted. The page would also need its own validation of the catalog JSON (today that is `RepoCatalogTests`), could not keep the rewrite byte for byte (`SetVerifiedAsync_EveryRepoCatalogFileWithAPinout_IsRewrittenByteForByteWhenTheFlagStays` pins that), and would turn the `Stale` check into a conflict between the editor and the reviewer. A fix goes through the JSON or `extract-pinouts --force`, and both leave a diff in git.
- *Reconstructed on 2026-12-27 from the code. The sessions record only that the page is flag-only.*

### Alternative 2: Leave verification to hand-edited JSON
- **Pros**: no code.
- **Cons**: slow and error-prone; the bottleneck stays.
- **Why not**: the gap is the reason the page exists.

## Consequences

### Positive
- Checking a pinout is comparing two things on one screen, and the write is narrow, atomic and checked for staleness.
- The page cannot be reached in production, and it takes no path from the client.

### Negative
- The catalog is loaded once per process, so a running chat sees the new flag only after a restart.
- No navigation link from the chat; the page is opened by its address.

### Risks
- A person can tick the box without comparing; the tool makes the check easy, it cannot enforce it.

**Revisit if**: reviews need edits or several reviewers (then a proper editor and audit trail), or the page is needed outside Development.

## Related

- Commits: 896c3b8 (pinout verification page)
- Code: `src/WingBuildHandbook.Core/Extraction/PinoutReviewer.cs`, `src/WingBuildHandbook.Web/Components/Pages/Review.razor`, `src/WingBuildHandbook.Web/Program.cs`
- Docs: CLAUDE.md "Ingest and catalog" (pinout verification rule); [ADR-0013](0013-deterministic-wiring-planner.md), [ADR-0016](0016-blazor-server-web-ui.md)
