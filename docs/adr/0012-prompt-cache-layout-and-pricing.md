# ADR-0012: Prompt-cache layout, configurable prices, and no answer cache

**Date**: 2026-11-25
**Recorded**: 2026-12-25 (retrospective; refined on 2026-11-30 and 2026-12-01)
**Status**: accepted
**Deciders**: Project owner, with Claude

## Context

A chat turn can make several model rounds (one per tool round), and each round resends the system prompt, the tool definitions
and the whole history. In a live debug run only the system prompt and tools were read from cache while the input grew turn after
turn. The owner pays from a personal budget, so per-turn cost is shown and has to be right. Questions rarely repeat word for word.

## Decision

A top-level cache breakpoint lets the API cache up to the last message, and one breakpoint on the system block covers tools and system
together; there is none on the tools. The history lifetime is `Claude:HistoryCacheTtl`: 5 minutes by default (CLI) and 1 hour in the web app,
where users pause longer between questions. Prices come from the optional `Claude:Pricing` section, including cache read and write
prices; where those are not set, the usual multiples of the input price are used. A turn's usage sums every round, not only the last. Chat answers themselves are not cached.

## Alternatives Considered

### Alternative 1: Cache only the system prompt and tools
- **Why not**: this was the first version. History is the largest part of the input after a few turns, and caching the tail made the same chat roughly twice as cheap in a measured run.

### Alternative 2: A 5-minute lifetime in the web app too
- **Why not**: the whole history would be rewritten at the higher cache-write price after each pause.

### Alternative 3: Hard-coded prices and cache multipliers
- **Why not**: prices change, and a fixed read multiplier overstated the cache-read cost on one model; prices stay in configuration.

### Alternative 4: Cache complete answers
- **Why not**: context and catalog change, questions seldom repeat exactly, and prompt caching already covers the expensive part.

## Consequences

### Positive
- Cheaper multi-round turns; the cost shown by `chat --debug` and `eval` is the whole turn.

### Negative
- A cache write costs more than a plain read; a 1-hour entry is dearer to write.

### Risks
- A longer breakpoint may not come after a shorter one, so the system and history breakpoints share one lifetime.

**Revisit if**: the cache lifetime options or cache pricing change, or usage grows enough that an answer cache would pay off.

## Related

- Commits: 68d59e6 (cache the conversation tail), 2426ff9 (whole-turn tokens, time and cost), dec68cb (cache pricing), cc212e7 (advisor improvements)
- Code: `src/WingBuildHandbook.Infrastructure/Claude/ClaudeConversation.cs` (`BuildParams`), `ClaudeOptions.cs`; `src/WingBuildHandbook.Core/Usage/TokenUsage.cs`, `ClaudePricing.cs`; `src/WingBuildHandbook.Web/appsettings.json`
- Docs: [0004-single-agent-hand-written-tool-loop.md](0004-single-agent-hand-written-tool-loop.md)
