# ADR-0035: A stdio MCP server over the same tool schemas

**Date**: 2026-12-22
**Recorded**: 2026-12-25 (retrospective), revised 2026-12-27 after checking its claims against the code
**Status**: accepted
**Deciders**: Project owner, with Claude

## Context

The deterministic engines (compatibility, estimator, propulsion sizer, wiring planner) and the catalog are the core of the
project ([ADR-0003](0003-agentic-rag-over-typed-catalog.md)). The model that phrases the answer is only one possible client. An MCP server lets a user's own client (Claude
Desktop, VS Code, the MCP inspector) call the tools with the model on the user's side, at $0 for the project, and it can be
tested with no LLM. It also shows "code decides" with MCP as only the transport. The roadmap plan behind [ADR-0030](0030-roadmap-ordered-by-cost-to-test.md) (a local file, not in the repository) listed it as a thin host over the
engines, checked with the MCP inspector, with `search_docs` on Ollama.

## Decision

A thin host, `WingBuildHandbook.Mcp`, serves the tools over stdio with the `ModelContextProtocol` package, using the low-level
list and call handlers rather than attribute-declared tools. The list comes from `ToolSchemas.All` and a call goes to
`AdvisorTools.DispatchAsync`, so the schemas and behaviour are the same as for the Claude agent. All seven tools are exposed. Each call gets
its own DI scope, so nothing accumulates between calls. Any failure, building `AdvisorTools` included, is a result with `isError`, not a protocol error; outages add
`unavailable: true`. The server exits with an error when `Data:Root` has no catalog files, and a bare `--Data:Root <path>`
(no `=`) is refused. Deterministic tools are annotated read-only and closed-world; `search_docs` is not read-only (it writes the
query-vector cache) and is open-world, and its description tells the client to treat results as untrusted data. It defaults to
`Embeddings:Provider` = `Ollama`. Logs go to stderr because stdout is the protocol.

The reasons behind the details:
- **A scope per call**: `AdvisorTools` keeps the chunks it retrieved so the grounding check can see them. That is state of one conversation, and an MCP server has none. The commit message records this.
- **Startup checks**: a client starts the process in its own working directory, so the relative default `Data:Root` can resolve to nothing, and the configuration binder drops a value written after a space without a word. Either mistake could leave the server on an empty catalog, where every part is "unknown" with no hint why. A review pass on 2026-12-22 found this, and `Program.cs` now stops with an error that names the folder.
- **Ollama by default**: the roadmap names `search_docs` on Ollama, in line with the $0 rule. *(Reconstructed 2026-12-27: it also means a desktop client needs no Google login. The sessions do not say so.)*

## Alternatives Considered

The sessions did not weigh alternatives 1 to 3. They are reconstructed on 2026-12-27 from the code and the project's constraints. Alternative 4 comes from the commit history.

### Alternative 1: Attribute-declared tools (`[McpServerTool]`)
- **Pros**: less code per tool, and the SDK builds each schema from the method signature.
- **Cons**: a second definition of each schema that could drift from `ToolSchemas`. The strict shape in `ToolSchemas` (every property required, optional ones nullable, "not given" values such as 0 or `Unspecified`, [ADR-0010](0010-strict-tool-schemas-16-nullable-budget.md)) is not what a method signature produces by default, so it would have to be rebuilt by hand in seven wrapper methods.
- **Why not**: the low-level handlers let `AdvisorMcpTools.List()` return `ToolSchemas.All` unchanged, so the agent and the server cannot disagree.

### Alternative 2: HTTP transport
- **Pros**: shareable and deployable.
- **Cons**: needs an ASP.NET Core host and authentication once it leaves localhost. With several users on the Vertex provider, every `search_docs` call would spend the owner's embedding quota, which clashes with the $0 rule of [ADR-0030](0030-roadmap-ordered-by-cost-to-test.md).
- **Why not**: stdio fits a local tool. The client starts the process, the credentials stay on the user's machine, and there is no network surface to protect. The ADR keeps HTTP as the revisit trigger.

### Alternative 3: An MCP endpoint inside the Blazor web host
- **Pros**: one process, and the DI graph is already there.
- **Cons**: it has the hosting and authentication costs of Alternative 2, and the tools would be reachable only while the chat site runs.
- **Why not**: a separate host reuses the same DI extension without tying the tools to the web UI.

### Alternative 4: Only the four tools the plan named
- **Pros**: smaller surface.
- **Cons**: none worth the cut.
- **Why not**: `find_components`, `get_component` and `estimate_build` came for free from the shared dispatcher.

## Consequences

### Positive
- The MCP server and the agent cannot drift apart; one schema and one dispatcher.
- The server can be tested with the MCP inspector and with unit tests, with no model needed.

### Negative
- No grounding check, no retry, no system prompt: it is a tool library, not the chat assistant.
- A client chooses the working directory, so `Data:Root` must be an absolute path.
- `search_docs` needs the Ollama container and the `fpv_docs_bge_m3` collection from an ingest with Ollama embeddings. Without them it returns `unavailable`. The other six tools read only the catalog and keep working.

### Risks
- A client's model reads datasheet text without the "untrusted content" system prompt; the warning travels in the `search_docs` description instead.

**Revisit if**: the tools must be shared across several users or deployed (then HTTP transport).

## Related

- Commits: 25753a2 (stdio MCP server over the advisor tools; the work started on 2026-12-22 and the commit is dated 2026-12-23)
- Code: `src/WingBuildHandbook.Mcp/Program.cs`, `src/WingBuildHandbook.Mcp/AdvisorMcpTools.cs`, `src/WingBuildHandbook.Mcp/appsettings.json`, `tests/WingBuildHandbook.Tests/Mcp/`
- Docs: ARCHITECTURE.md "Layers" (the `Mcp` row); [ADR-0010](0010-strict-tool-schemas-16-nullable-budget.md), [ADR-0030](0030-roadmap-ordered-by-cost-to-test.md)
