# ADR-0019: Claude on Vertex by default, one client factory for four platforms

**Date**: 2026-11-26 (platforms added 2026-12-02)
**Recorded**: 2026-12-25 (retrospective)
**Status**: accepted
**Deciders**: Project owner, with Claude

## Context

The project started on the Anthropic API with a personal key and a small credit balance. Embeddings already ran on Vertex AI with Application Default Credentials (ADR-0005), so there were two accounts, two bills and a separate key to manage.
Claude is available on Vertex, Amazon Bedrock and Azure AI Foundry, and the SDK packages for all of them produce the same client type.
Vertex and the other clouds have no server-side refusal fallback: a request the safety classifiers refuse ended the turn as declined.

## Decision

Claude runs on Vertex AI by default (`Claude:Provider`), in the `global` region, using the same GCP project and ADC as the embeddings. `ClaudeClientFactory.Create` builds an `AnthropicClient` for Vertex, the Anthropic API, Bedrock or Foundry; nothing else in the code knows which platform it is. A new platform is an enum value, a case in `Create` and a credentials resolver with tests. Model ids are the platform's own. Keys come only from user secrets or environment variables, never from appsettings. A refusal is re-served on another model: server-side on the Anthropic API, and by the SDK's `BetaRefusalFallbackHandler` on the three clouds. The default fallback model (`claude-opus-4-8`) exists on Vertex only; on Bedrock and Foundry the fallback stays off until `Claude:FallbackModel` is set.

## Alternatives Considered

### Alternative 1: Stay on the Anthropic API key
- **Pros**: the simplest path; server-side fallback.
- **Cons**: a second account, bill and key next to GCP, and the remaining credit was small.
- **Why not**: one GCP bill and one identity for both embeddings and Claude is simpler. The Anthropic API stays selectable.

### Alternative 2: Move to Gemini on GCP
- **Pros**: native to GCP, with a free trial.
- **Cons**: a large rework, and the project stops being a Claude project.
- **Why not**: the assistant advised against it and the owner went with Vertex: it would be a large rework for no engineering gain.

### Alternative 3: Claude through the GCP Marketplace
- **Pros**: billed through GCP.
- **Cons**: it still needs a separate Claude Console account and key.
- **Why not**: it brings back the second account the move was meant to remove.

### Alternative 4: A separate adapter project per Claude platform (as for embeddings)
- **Pros**: mirrors ADR-0028.
- **Cons**: the platforms differ only in how the client is created; the agent and extractors are unchanged.
- **Why not**: one factory class is enough. Provider-neutral chat is a different question (ADR-0004).

## Consequences

### Positive
- Switching platform is a configuration change; the agent, extractors and tests do not change.
- Credentials resolution is testable without a cloud account (`ClaudeClientFactoryTests`; `CreateFallbackHandler` is split out so tests need no ADC).

### Negative
- Each platform needs its own model id and its own settings: with the AWS chain, `Bedrock:Region` must match the chain's region, and the chain is re-read every five minutes (`RefreshingCredentials`).
- The fallback model is per platform and has no safe default off Vertex, because a guessed id would make the re-served request fail.

### Risks
- No live Bedrock or Foundry account has been used to check that every beta feature the agent relies on (strict tools, effort, top-level `cache_control`, structured outputs) is accepted there. If one is refused, the fix is a code change.

**Revisit if**: a Bedrock or Foundry account is available to test against, or the SDK adds server-side fallback on the clouds.

## Related

- Commits: d4a7309 (Vertex default), cc212e7 (client-side refusal fallback), 0c8e4c8 (Bedrock and Foundry)
- Code: `src/WingBuildHandbook.Infrastructure/Claude/ClaudeClientFactory.cs`, `ClaudeOptions.cs`
- Docs: `ARCHITECTURE.md` ("Claude providers"), [0004-single-agent-hand-written-tool-loop.md](0004-single-agent-hand-written-tool-loop.md), [0005-local-runtime-vertex-embeddings.md](0005-local-runtime-vertex-embeddings.md), [0028-embedding-providers-as-adapter-projects.md](0028-embedding-providers-as-adapter-projects.md)
