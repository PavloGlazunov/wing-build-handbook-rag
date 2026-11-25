# FpvBuildAdvisor

RAG-based engineering assistant for fixed-wing drone builds: picks components for a set of requirements,
checks their compatibility deterministically, and answers pinout / wiring questions with citations into
the manufacturer datasheets.

Learning / portfolio project: .NET 10, Claude API (tool use, structured outputs, vision), Vertex AI
embeddings, Qdrant vector store running locally in Podman.

```
  data/datasheets/<id>/*.pdf|md ─┐
  data/guides/*.pdf|md ──────────┼─► ingest ──► chunks ──► Vertex embeddings ──► Qdrant (fpv_docs)
                                 │     └─► diagram pages ──► Claude vision ──► text chunks
                                 │     └─► datasheets ──► Claude structured output ──► data/catalog/<id>.json
                                 └──────────────────────────────────────────────────────────────────────
  chat ─► Claude tool loop: find_components | get_component | check_compatibility | estimate_build | search_docs
```

Status: in progress. See `docs/superpowers/specs/` for the design and `docs/superpowers/plans/` for the plan.
