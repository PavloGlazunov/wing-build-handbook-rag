# ADR-0037: A pinout is cross-checked against the iNav target files, as a dev-time command

**Date**: 2026-12-27
**Status**: accepted
**Deciders**: Project owner, with Claude

## Context

A pinout is read from a datasheet diagram by a model, and a misread pad becomes a wrong solder joint in a wiring plan
([ADR-0013](0013-deterministic-wiring-planner.md)). A person checks the pads against the same datasheet before `verified` is set
([ADR-0036](0036-pinout-review-page.md)), so a misreading that the person also misses passes. iNav's `target.h` and `target.c` are a second,
machine-readable statement of what the same board exposes: UARTs, I2C buses, PWM timers and channels. They are GPL-3 and the repo is
Apache-2.0, so they cannot be committed. The catalog pinout is shared by iNav and ArduPlane, so a difference only says that iNav differs.

## Decision

`Domain/Targets` holds a pure parser of `target.h` and `target.c` (`TargetParser`), a cross-check against a catalog `Component`
(`TargetCrossCheck`) and a Markdown renderer. The CLI command `check-targets [--component <id>]` prints the report; it calls no model, no network and no
Qdrant, and it writes nothing. The mapping from catalog id to iNav target name and the pinned iNav tag are in `data/targets/targets.json`, outside the
catalog. `scripts/fetch-inav-targets.ps1` downloads the two files per target at that tag into `data/targets/<TARGET>/`, which is git-ignored.
Each check is Match, Mismatch or Unknown, and a null catalog field is Unknown, as in `CompatibilityChecker`. The exit code is 1 on any Mismatch or
problem, and a `#if` in the target makes its sets a union, which the report says.

`pwm.count` compares the number of `S<n>` pads in the catalog with the number of `S<n>`-labelled outputs in `target.c`. The catalog `servoOutputs` and
iNav's `MAX_PWM_OUTPUT_PORTS` count different things (ArduPilot counts the LED pad as PWM12, iNav does not), so the report quotes both as information only.

## Alternatives Considered

### Alternative 1: A catalog field `inavTarget`
- **Pros**: the mapping sits next to the component it describes.
- **Cons**: it touches `Component`, `CatalogJson`, `RepoCatalogTests` and the `get_component` output.
- **Why not**: the check is a dev-time tool and the field would be read by nothing else. The mapping file keeps the catalog model unchanged.

### Alternative 2: Run the check inside `extract-pinouts` or `ingest`
- **Pros**: no extra command to remember; every new pinout is checked on creation.
- **Cons**: it ties a check that costs nothing to flows that call Claude.
- **Why not**: the check should be cheap to run on its own, after a hand edit or before a review, with no credentials.

### Alternative 3: A chat tool or a web surface
- **Pros**: a user could ask whether a pinout agrees with iNav.
- **Cons**: it adds an eighth strict-schema tool, or another page.
- **Why not**: the check serves the person who verifies a pinout, not the person who builds a wing. A new tool also means `eval --record` again.

## Consequences

### Positive
- A second source, separate from the datasheet transcription, can disagree with a misread pad before a person sets `verified`, at no cost and with no model.
- The catalog model, the agent tools and the eval cassettes are untouched. The parser and the check have unit tests on small synthetic fixtures in iNav's syntax.
- The pinned tag makes a report reproducible.

### Negative
- One board is covered today: `matek-f405-wte` is the only flight controller with a verified pinout and a mapped target. For it, all five checks match and the command exits 0.
  `pwm.count` finds 11 S pads and 11 S outputs. The report also lists `servoOutputs` 12 and `MAX_PWM_OUTPUT_PORTS` 11, and does not count that gap as a mismatch.
- The view is iNav-only. A mismatch can be a pad that is right for ArduPlane and not for iNav.
- Where a target has `#if` variants the sets are a union, so a pad that exists in only one variant passes.
- The parser reads line patterns only. Block comments and macros that hide a definition are not handled.
- The fetched files exist only on the machines that ran the script, so CI skips the test on the real board.

### Risks
- A target file changes shape in a later iNav tag and the parser misses a definition. The tag is pinned for that reason: it is bumped on purpose, with the
  fetch script and the real-board test run again.
- A person reads a Match as proof. It means two sources agree, not that either is right.

**Revisit if**: more boards get verified pinouts (then map them), ArduPilot hwdef files are wanted as a second source, or `#if` unions hide a real error.

## Related

- Commits: 4bcd9cb (parser), a08540d (`#if` flag also read from `target.c`), e1826f0 (cross-check), 5ba6a28 (command and fetch script), 5402ad3 (edge cases in the mapping and `pwm.timers`), 13de875 (`pwm.count` compares S pads with S outputs)
- Code: `src/WingBuildHandbook.Domain/Targets/`, `src/WingBuildHandbook.Core/Targets/TargetMapping.cs`, `src/WingBuildHandbook.Cli/Commands/CheckTargetsCommand.cs`, `data/targets/targets.json`, `scripts/fetch-inav-targets.ps1`
- Docs: ARCHITECTURE.md "Catalog"; [ADR-0007](0007-hand-collected-corpus-pdfs-not-in-git.md) (third-party files stay out of git), [ADR-0008](0008-catalog-from-structured-outputs.md), [ADR-0013](0013-deterministic-wiring-planner.md), [ADR-0036](0036-pinout-review-page.md)
