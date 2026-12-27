# ADR-0001: Record architecture decisions

**Date**: 2026-12-25
**Status**: accepted
**Deciders**: Project owner, with Claude

## Context

Until now the reasons behind the architecture lived in three places. `ARCHITECTURE.md` held eight short decisions without alternatives or dates.
`EVALS.md` held experiment results. The rest, including the options that were weighed and rejected, was only in the transcripts of the
coding sessions that built the project (2026-11-25 to 2026-12-25). A transcript is not a document anyone reads, and it is not in the repository.

## Decision

Significant architectural decisions are recorded as numbered ADRs in `docs/adr/`, in the lightweight Nygard format from `template.md`.
ADRs 0002 to 0036 were reconstructed on 2026-12-25 from the session history, the commit log and the current code. Each one carries its original date and a
`Recorded` line that marks it as retrospective.

A change to a recorded decision gets a new ADR that supersedes the old one. The old ADR keeps its text and gets the status `superseded by ADR-NNNN`.

## Alternatives Considered

### Alternative 1: Keep the "Decisions" section in ARCHITECTURE.md
- **Pros**: one file, already there.
- **Cons**: no room for rejected alternatives and consequences without bloating the file. No per-decision history or status.
- **Why not**: the section is now a short index that points to the ADRs, so there is one source of truth.

### Alternative 2: Leave the history in the session transcripts
- **Pros**: no work.
- **Cons**: not in the repository, not searchable by a new contributor, and lost when the transcripts are cleaned.
- **Why not**: the reasons for a decision are what a transcript loses first.

## Consequences

### Positive
- The rejected options and the reasons are in the repository next to the code.
- `docs/adr/README.md` is an index a reader can scan in a minute.

### Negative
- Retrospective ADRs are a reading of the history, not a first-hand record. Where the history did not record a reason, the ADR says so.
- One more document to keep current: a decision that changes needs a new ADR.

### Risks
- ADRs drift from the code. Mitigation: each ADR lists the code paths and commits it describes, and `CLAUDE.md` tells the agent to write a superseding ADR when it changes a recorded decision.

**Revisit if**: the number of ADRs makes the index hard to scan, or the format is too heavy for the decisions being recorded.

## Related

- Skill: `.claude/skills/architecture-decision-records/` (local, from ECC, see `.claude/skills/ECC.SOURCE.txt`)
- Docs: [ARCHITECTURE.md](../../ARCHITECTURE.md), [EVALS.md](../../EVALS.md)
