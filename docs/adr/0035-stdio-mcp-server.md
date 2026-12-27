# ADR-0035: A stdio MCP server over the same tool schemas

**Date**: 2026-12-22
**Recorded**: 2026-12-25 (retrospective)
**Status**: accepted
**Deciders**: Project owner, with Claude

## Context

The deterministic engines (compatibility, estimator, propulsion sizer, wiring planner) and the catalog are the core of the
project ([ADR-0003](0003-agentic-rag-over-typed-catalog.md)). The model that phrases the answer is only one possible client. An MCP server lets a user's own client (Claude
Desktop, VS Code, the MCP inspector) call the tools with the model on the user's side, at $0 for the project, and it can be
tested with no LLM. It also shows "code decides" with MCP as only the transport.

## Decision

A thin host, `WingBuildHandbook.Mcp`, serves the tools over stdio with the `ModelContextProtocol` package, using the low-level
list and call handlers rather than attribute-declared tools. The list comes from `ToolSchemas.All` and a call goes to
`AdvisorTools.DispatchAsync`, so the schemas and behaviour are the same as for the Claude agent. All seven tools are exposed. Each call gets
its own DI scope, so nothing accumulates between calls. Any failure, building `AdvisorTools` included, is a result with `isError`, not a protocol error; outages add
`unavailable: true`. The server exits with an error when `Data:Root` has no catalog files, and a bare `--Data:Root <path>`
(no `=`) is refused. Deterministic tools are annotated read-only and closed-world; `search_docs` is not read-only (it writes the
query-vector cache) and is open-world, and its description tells the client to treat results as untrusted data. It defaults to
`Embeddings:Provider` = `Ollama`. Logs go to stderr because stdout is the protocol.

## Alternatives Considered

### Alternative 1: Attribute-declared tools (`[McpServerTool]`)
- **Pros**: less code per tool.
- **Cons**: a second definition of each schema that could drift from `ToolSchemas`.
- **Why not**: the session history implies this by choosing low-level handlers; it does not argue it further.

### Alternative 2: HTTP transport
- **Pros**: shareable and deployable.
- **Cons**: needs hosting and authentication.
- **Why not**: not discussed in the session. stdio was taken following the guidance that a local tool for a CLI or desktop host uses stdio.

### Alternative 3: Only the four tools the plan named
- **Pros**: smaller surface.
- **Cons**: none worth the cut.
- **Why not**: `find_components`, `get_component` and `estimate_build` came for free from the shared dispatcher.

## Consequences

### Positive
- The MCP server and the agent cannot drift apart; one schema and one dispatcher.
- Testable with the MCP inspector and with unit tests, no model needed.

### Negative
- No grounding check, no retry, no system prompt: it is a tool library, not the chat assistant.
- A client chooses the working directory, so `Data:Root` must be an absolute path.

### Risks
- A client's model reads datasheet text without the "untrusted content" system prompt; the warning travels in the `search_docs` description instead.

**Revisit if**: the tools must be shared across several users or deployed (then HTTP transport).

## Related

- Commits: 25753a2 (stdio MCP server over the advisor tools)
- Code: `src/WingBuildHandbook.Mcp/Program.cs`, `src/WingBuildHandbook.Mcp/AdvisorMcpTools.cs`, `tests/WingBuildHandbook.Tests/Mcp/`
- Docs: ARCHITECTURE.md "Layers" (the `Mcp` row); [ADR-0010](0010-strict-tool-schemas-16-nullable-budget.md), [ADR-0030](0030-roadmap-ordered-by-cost-to-test.md)
