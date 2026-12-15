# ADR-003: Deterministic Local Feature-Hashing Embeddings as Default Provider

- **Status:** Accepted
- **Date:** 2026-04-06
- **Scope:** Embedding Pipeline (`DocIntel.Application.Abstractions.IEmbeddingProvider`, `DocIntel.Infrastructure.Embeddings`)

## Context

RAG platforms depend on text embeddings during both document ingestion and query execution. Making an external neural embedding API (OpenAI, Gemini, Azure OpenAI) a hard prerequisite creates serious friction:
- Local developers and containerized demos cannot run without provisioning paid API keys.
- CI pipelines become slow, non-deterministic, and vulnerable to rate limits or upstream outages.
- Unit and integration tests asserting ranking stability break whenever external providers silently update embedding models.

At the same time, production deployments must be able to plug in commercial neural embedding models without refactoring domain or persistence code.

## Decision

We abstract embedding generation behind `IEmbeddingProvider` and ship two implementations selected via configuration (`Embeddings:Provider`):

1. **Default Provider — `DeterministicEmbeddingProvider` (`local-deterministic-hash-v1`):**
   - Produces fixed **256-dimensional L2-normalized** float vectors completely in-process with zero external network calls or model downloads.
   - Uses **64-bit FNV-1a signed feature hashing** (mapping each feature to a bucket `hash % 256` with sign bit `hash >> 63` to reduce collision bias).
   - Combines **word-level tokens** (weight `1.0`) with **character trigrams** for tokens of length $\ge 4$ (weight `0.35`), providing morphological resilience (e.g., *encrypt / encrypted / encryption*).
2. **External Adapter — `HttpEmbeddingProvider`:**
   - Activated by setting `Embeddings:Provider` to `OpenAI` or `Gemini` alongside `Embeddings:Endpoint`, `Embeddings:ApiKey`, and `Embeddings:Model`.
   - Implements the exact same `IEmbeddingProvider` contract so `RagService`, `DocumentIngestionWorker`, and `HybridSearchEngine` remain completely provider-agnostic.
3. **Provider Attribution:** `QueryResponse.EmbeddingProvider` surfaces the active provider identifier on every query response for operational transparency.

## Alternatives Considered

| Option | Pros | Cons / Why Rejected |
| --- | --- | --- |
| Mandatory external API (OpenAI/Gemini) | Strong semantic representations | Breaks zero-config local dev, adds CI flakiness, cost, and secret management burden. |
| Bundled local ONNX / transformer model | True neural embeddings offline | Adds 150–500 MB binary model assets, slower container builds, and higher CPU/RAM footprint in CI. |
| Random / constant mock embeddings for tests | Trivial to implement | Renders cosine similarity and ranking tests meaningless. |

## Consequences

### Positive
- **Zero-key local quickstart & deterministic CI:** Full ingestion, hybrid retrieval, and load tests execute offline with 100% reproducible vectors across Windows, Linux, and Docker.
- **Sub-millisecond embedding latency:** Eliminates network round-trips during local development and high-throughput benchmarks.
- **Drop-in production upgrade:** Switching to OpenAI or Gemini embeddings requires only environment configuration.

### Trade-offs & Mitigations
- **Limited Deep Synonymy Locally:** Hash + trigram embeddings capture lexical and morphological similarity rather than deep cross-lingual or abstract conceptual similarity. **Mitigation:** Pair with Okapi BM25 + RRF (ADR-002) and document clearly that `Embeddings:Provider=OpenAI|Gemini` should be enabled for production semantic recall; note that changing providers requires re-indexing existing `DocumentChunks` so vector spaces match.
