# ADR-002: Hybrid Retrieval Using Okapi BM25, Cosine Similarity, and Reciprocal Rank Fusion (RRF)

- **Status:** Accepted
- **Date:** 2026-04-06
- **Scope:** Retrieval Engine (`DocIntel.Application.Rag.HybridSearchEngine`)

## Context

Enterprise document search spans two very different query patterns:
- **Exact lexical queries:** Contract IDs, error codes, product SKUs, legal clause references, and rare acronyms where exact term matching is essential.
- **Conceptual / morphological queries:** Natural-language questions where phrasing differs from the source chunk.

Relying solely on dense vector similarity underperforms on exact identifiers and rare tokens, while relying solely on lexical search misses semantically related passages. Combining raw vector cosine similarity ($[-1, 1]$) with raw Okapi BM25 scores ($[0, \infty)$) via a weighted linear sum is fragile because BM25 distributions vary significantly across tenants and query lengths.

## Decision

We implement **Hybrid Retrieval fused via Reciprocal Rank Fusion (RRF)** in `HybridSearchEngine.RankHybrid`:

1. **Dense Vector Channel:** Compute cosine similarity between the query embedding and each indexed chunk embedding (`HybridSearchEngine.CosineSimilarity`).
2. **Lexical Channel (Okapi BM25):** Tokenize query and chunk content via `TextTokenizer` and compute Okapi BM25 with standard parameters $k_1 = 1.5$ and $b = 0.75$ across the active tenant's indexed corpus (`HybridSearchEngine.ComputeBm25Scores`).
3. **Reciprocal Rank Fusion ($k = 60$):** Rank chunks independently in both channels ($r_{\text{vec}}, r_{\text{bm25}} \in \{1 \dots N\}$) and compute:
   $$\text{RRF}(c) = \frac{1}{60 + r_{\text{vec}}(c)} + \frac{1}{60 + r_{\text{bm25}}(c)}$$
   A small deterministic tie-breaker (`+1e-4` when $\text{BM25}(c) > 0$, followed by descending `bm25Score`, then `vectorScore`) breaks ties consistently in favor of chunks with direct lexical evidence.
4. **Explainable Citations:** Every `CitationDto` returns the fused `Score` alongside individual `VectorScore`, `Bm25Score`, `PageNumber`, and `ChunkIndex` so operators and end users can inspect why a passage ranked highly.

## Alternatives Considered

| Option | Pros | Cons / Why Rejected |
| --- | --- | --- |
| Dense vector search only | Captures semantic similarity | Misses exact identifiers, SKUs, and rare domain terms. |
| BM25 / SQL Full-Text only | Fast exact matching | Weak recall on paraphrases and morphological variations. |
| Weighted linear score blend ($\alpha \cdot \text{vec} + (1-\alpha) \cdot \text{bm25}$) | Tunable weights | Sensitive to score normalization drift across heterogeneous tenant corpora. |
| Cross-encoder neural reranker | Highest precision on top-$N$ | Requires GPU/external inference latency and cost on every query; can be added as an optional Stage-2 reranker later. |

## Consequences

### Positive
- Scale-invariant fusion requires no per-tenant score calibration or normalization hacks.
- Consistently outperforms either individual retrieval channel across mixed enterprise workloads.
- Transparent per-channel scores simplify debugging, evaluation, and citation trust in the React UI.

### Trade-offs & Mitigations
- **Per-Tenant In-Memory Corpus Scan:** Loading tenant chunks into memory for scoring is fast (sub-50ms for thousands of chunks per tenant) but scales linearly with tenant chunk count. **Mitigation:** Pair with tenant-partitioned query caching (ADR-004), indexed metadata pre-filtering (`Category`, `TagsJson`), and migrate vector pre-filtering to ANN / SQL Server native `VECTOR` indexing when single-tenant corpora exceed ~50k chunks.
