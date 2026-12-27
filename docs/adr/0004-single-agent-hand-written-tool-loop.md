# ADR-0004: One agent with a hand-written tool loop; no IChatClient, SDK tool runner or agent framework

**Date**: 2026-11-25
**Recorded**: 2026-12-25 (retrospective; reaffirmed 2026-11-30, 2026-12-19 and 2026-12-22)
**Status**: accepted
**Deciders**: Project owner, with Claude

## Context

The assistant needs a loop of model call, tool calls, tool results and final answer. The loop relies on Claude features that vary by
provider: prompt-cache breakpoints, thinking blocks that must be returned with their signature, strict tool schemas, stop details and an
effort setting. The only cycle in the flow is model, tool, model; the only correction step is one grounding retry. The decision was
tested several times: when a provider-neutral abstraction was offered at the start, when other chat vendors were discussed, and when
agent frameworks and "agentic RAG" patterns were compared.

## Decision

One agent runs a hand-written loop against the Anthropic Messages API (beta surface, strict tools, configurable effort). All results of a
turn's tool calls go back in one user message, and a failed turn is rolled back so the history stays valid. The loop is not behind
`IChatClient` and does not use a framework.

## Alternatives Considered

### Alternative 1: The SDK's tool runner
- **Pros**: less code.
- **Cons**: less control over the loop.
- **Why not**: a hand-written loop gives full control and is the point of a learning project.

### Alternative 2: A provider-neutral `IChatClient` loop
- **Pros**: other vendors become configuration.
- **Cons**: it cannot carry cache breakpoints, thinking round trips, strict tools or refusal fallback without leaking provider details.
- **Why not**: Claude would lose prompt caching and strict tools. A neutral seam was added one level higher instead (ADR-0029).

### Alternative 3: Agent frameworks (Semantic Kernel, AutoGen, LangGraph/LangChain, Azure AI Agent Service)
- **Pros**: ready-made orchestration.
- **Cons**: they abstract away the Claude-specific features above; the Azure service would also tie hosting to Azure.
- **Why not**: no gain for one agent with a short loop.

### Alternative 4: A fixed chain, or an explicit graph
- **Why not**: a chain is too rigid, since a pinout question needs the wiring planner and no retrieval while a build question may need every tool in one turn. A graph has no real cycles to model: the single correction is one `if`.

### Alternative 5: Multiple cooperating agents
- **Why not**: the analysis is done by deterministic code, so more agents only add cost and non-determinism.

## Consequences

### Positive
- Full control of caching, retry, rollback and the question limit; the same loop serves the CLI, the web chat and (through the tool schemas) the MCP server.

### Negative
- The loop, streaming and history handling are the project's to maintain.

### Risks
- A new Claude feature must be wired by hand; contained in one class, `ClaudeConversation`.

**Revisit if**: a flow needs parallel branches, state kept across sessions, human approval or several cooperating agents, or an eval case shows a task one agent cannot do.

## Related

- Commits: b118bcf (advisor agent and chat), 68d59e6 (cache the conversation tail), 9cc2a62 (agent policy moved to Core)
- Code: `src/WingBuildHandbook.Core/Agent/AdvisorAgent.cs`, `IModelConversation.cs`; `src/WingBuildHandbook.Infrastructure/Claude/ClaudeConversation.cs`
- Docs: [0029-domain-project-and-model-conversation-port.md](0029-domain-project-and-model-conversation-port.md), [0012-prompt-cache-layout-and-pricing.md](0012-prompt-cache-layout-and-pricing.md), [0035-stdio-mcp-server.md](0035-stdio-mcp-server.md); ARCHITECTURE.md, Decisions section
