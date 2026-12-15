# ADR-004: Tenant-Partitioned Query Caching with Generation-Based Invalidation

- **Status:** Accepted
- **Date:** 2026-04-06
- **Scope:** Retrieval Caching & Analytics (`DocIntel.Application.Abstractions.ITenantCache`, `DocIntel.Infrastructure.Caching.InMemoryTenantCache`)

## Context

Enterprise RAG workloads exhibit high query repetition: teams repeatedly ask similar compliance, policy, or runbook questions across sessions. Re-executing SQL chunk fetches, JSON vector deserialization, and hybrid BM25 + cosine ranking on every identical query wastes CPU, increases database load, and pushes p95 latency toward our 250ms SLA ceiling.

However, naïve response caching in a multi-tenant RAG system introduces two critical hazards:
1. **Cross-Tenant Cache Poisoning:** Keying cached answers only by normalized query text allows Tenant B to receive cached citations originating from Tenant A's private documents.
2. **Stale Evidence After Mutations:** Ingesting, updating, or deleting a document must immediately invalidate previously cached query responses for that tenant without flushing unrelated tenants' warm caches or allowing in-flight queries to repopulate stale results.

## Decision

We introduce a dedicated `ITenantCache` abstraction implemented by `InMemoryTenantCache`, enforcing **strict per-tenant key partitioning** and **atomic generation-based invalidation**:

1. **Canonical Tenant-Partitioned Key (`InMemoryTenantCache.BuildCacheKey`):**
   Every cache entry requires a non-empty `Guid tenantId` sourced exclusively from the resolved `ITenantContext` (never from untrusted raw headers):
   ```text
   t:{tenantId:N}:g:{generation}:{category}:{key}
   ```
   Two tenants executing the exact same query under the same `category` and `key` can never collide.
2. **O(1) Atomic Generation Invalidation (`InvalidateTenant`):**
   - Each tenant tracks a monotonic `long` generation counter updated via `Interlocked.Increment`.
   - Any corpus mutation (`IngestDocumentAsync`, `ProcessQueuedDocumentAsync` completion, `DeleteDocumentAsync`) calls `InvalidateTenant(tenantId)`, instantly shifting all subsequent lookups for that tenant to the new generation while pruning stale entries belonging exclusively to prior generations of that tenant.
   - Sibling tenants' hot cache entries remain 100% intact.
3. **Concurrent Write-Race Guard:**
   - Before storing a newly computed value from `factory`, `GetOrCreateAsync` re-checks `GetTenantGeneration(tenantId) == generation`. If a document mutation occurred while the query was in flight, the stale computation is returned to the caller without poisoning the new generation.
4. **Bounded TTL & Observability (`TenantCacheStats`):**
   - Entries expire after a configurable TTL (default **5 minutes**, injectable via `TimeProvider` for deterministic unit testing).
   - Thread-safe hit/miss counters (`GetStats()`) feed `TenantAnalyticsDto.CacheHitRatePercent`, and cache lookups always run **after** authentication, scope checks (`query:run`), and tenant resolution.

## Alternatives Considered

| Option | Pros | Cons / Why Rejected |
| --- | --- | --- |
| Global query cache keyed by query string | Simplest implementation | Catastrophic cross-tenant data leakage vulnerability. |
| Clearing the entire cache on any document write | Guaranteed freshness | Noisy-neighbor thrashing: one tenant's bulk upload evicts every other tenant's warm cache. |
| Wildcard key eviction (`SCAN`/`DEL tenant:*`) in distributed cache | Eager key removal | O(N) latency spikes under load and race windows with concurrent readers. |
| No caching (always hit SQL Server + ranker) | Zero invalidation complexity | Higher DB I/O and degraded p95 latency under concurrent repeated queries. |

## Consequences

### Positive
- **Isolation by Construction:** Cross-tenant leakage via cache is structurally prevented by mandatory `Guid tenantId` validation and canonical key prefixing.
- **Race-Free Freshness:** Generation bumping plus pre-insert generation verification guarantees newly indexed or deleted documents are reflected immediately.
- **Distributed-Ready Contract:** Swapping `InMemoryTenantCache` for a Redis-backed `ITenantCache` implementation preserves the exact same `t:{tenantId:N}:g:{generation}:{category}:{key}` schema and atomic `INCR` generation semantics.

### Trade-offs & Mitigations
- **Single-Node Memory Scope:** `InMemoryTenantCache` is local to one API process. **Mitigation:** Keep the `ITenantCache` boundary clean so multi-replica deployments can plug in a Redis/Valkey implementation with shared generation keys without touching `RagService`.
- **Memory Growth Under High Cardinality:** Distinct query strings accumulate until TTL expiry. **Mitigation:** Short default TTL (5 minutes) combined with older-generation pruning on `InvalidateTenant`.
