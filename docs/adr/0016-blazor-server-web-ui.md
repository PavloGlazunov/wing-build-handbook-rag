# ADR-0016: Blazor Server for the web UI, over shared DI

**Date**: 2026-11-25
**Recorded**: 2026-12-25 (retrospective)
**Status**: accepted
**Deciders**: Project owner, with Claude

## Context

The first version was a console chat; a web UI was a non-goal of v1 (a Telegram bot and a web API with a simple front end had both lost to the console).
Later the same day the owner asked what the front end would be. Two things need a browser: a Mermaid wiring diagram, and live display of tool calls, sources and grounding warnings.
The agent, its keys and the catalog already live on the server, and all logic sits in Core.

## Decision

The web host is a Blazor Web App in interactive server mode. Streaming goes over SignalR, and the page uses the same DI container as the CLI. `ChatSession` lives in Core and keeps a conversation's entries, live tool calls and per-turn statistics, so the Razor page only renders. `AnswerHtml` (Core) turns the model's markdown into safe HTML, and a small script turns Mermaid code blocks into diagrams. One Blazor circuit is one DI scope, so the scoped `AdvisorTools` (retrieved chunks, attached components) belongs to exactly one conversation.

## Alternatives Considered

### Alternative 1: Static page plus a Minimal API
- **Pros**: no SignalR, plain HTTP.
- **Cons**: the front end is hand-written JavaScript and the showcase value in a .NET project is weaker.
- **Why not**: Blazor reuses the C# types and DI directly.

### Alternative 2: Blazor WebAssembly
- **Pros**: runs in the browser.
- **Cons**: needs an HTTP contract between client and server for no gain, because the agent and the API keys stay on the server anyway.
- **Why not**: the contract would be pure overhead.

### Alternative 3: No front end (Mermaid only in the README)
- **Pros**: nothing to build.
- **Cons**: no way to see tool calls, sources or the diagram in a conversation.
- **Why not**: the browser is where the wiring answer is most useful.

## Consequences

### Positive
- The host holds no logic: `ChatSession` is unit-tested without bUnit (the test project has no UI test library).
- A second host (the MCP server, ADR-0035) reuses the same Core without changes.

### Negative
- Needs a live SignalR connection; the conversation lives and dies with its circuit.
- Features that touch the browser (the Mermaid script, file upload) have no automated UI test.

### Risks
- Model output reaches the page as HTML. `AnswerHtml` sanitises it and has its own tests (`AnswerHtmlTests`).

**Revisit if**: a client that is not a browser needs the chat over HTTP, or the agent and keys stop living on the server.

## Related

- Commits: 7d6775e (Blazor chat), 646ef22 (`ChatSession`), edb52ae (`AnswerHtml`), 1a5249c (shared registration, scoped `AdvisorTools`), d2fe2ce (docs)
- Code: `src/WingBuildHandbook.Web/Program.cs`, `src/WingBuildHandbook.Web/Components/Pages/Chat.razor`, `src/WingBuildHandbook.Core/Agent/ChatSession.cs`, `src/WingBuildHandbook.Core/Rendering/AnswerHtml.cs`
- Docs: [0026-attached-pdf-lives-in-conversation.md](0026-attached-pdf-lives-in-conversation.md), [0035-stdio-mcp-server.md](0035-stdio-mcp-server.md), [0036-pinout-review-page.md](0036-pinout-review-page.md)
