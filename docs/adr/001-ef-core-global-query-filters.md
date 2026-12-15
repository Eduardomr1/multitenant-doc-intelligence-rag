# ADR-001: Multi-Tenant Data Isolation via EF Core Global Query Filters

- **Status:** Accepted
- **Date:** 2026-04-06
- **Scope:** Persistence (`DocIntel.Infrastructure.Persistence`), Request Pipeline (`DocIntel.Api.Middleware`)

## Context

DocIntel stores documents, vector chunks, query logs, API keys, chat sessions, and audit events for multiple organizations inside a shared SQL Server database (`DocIntelDb`). A single missing `WHERE TenantId = @tenantId` predicate in any endpoint, background job, or repository method would result in a severe cross-tenant data leak.

We need an isolation mechanism that:
1. Enforces tenant scoping automatically across all ORM reads and updates.
2. Fails closed whenever a request or background scope has not resolved a valid tenant.
3. Remains compatible with SQL Server LocalDB, containerized SQL Server, and in-memory/SQLite integration tests.

## Decision

We implement centralized multi-tenant isolation using **EF Core 9 Global Query Filters** backed by a request-scoped `ITenantContext`:

1. **Entity Marker (`ITenantScoped`):** Every tenant-owned entity (`Document`, `DocumentChunk`, `QueryLog`, `TenantApiKey`, `AuditEvent`, `ChatSession`, `ChatMessage`) implements `ITenantScoped` with a non-nullable `Guid TenantId`.
2. **Fail-Closed Query Filter (`DocIntelDbContext`):** Each tenant-scoped entity registers:
   ```csharp
   entity.HasQueryFilter(x => _tenantContext.IsResolved && x.TenantId == _tenantContext.TenantId);
   ```
   If `TenantResolutionMiddleware` has not resolved a tenant (`IsResolved == false`), EF Core queries evaluate to zero rows instead of returning unfiltered data.
3. **Request & Auth Binding (`TenantResolutionMiddleware`):** Every `/api/*` request resolves `MutableTenantContext` via hashed API key (`X-Api-Key` / `Authorization: Bearer`) or development header fallback (`X-Tenant-Id`). Supplying both headers with mismatched tenants is rejected with `403 Forbidden`.
4. **Leading-Tenant Indexing:** All SQL Server nonclustered indexes on tenant-scoped tables lead with `TenantId` (e.g., `(TenantId, CreatedAt DESC)`, `(TenantId, DocumentId, ChunkIndex)`), turning global filter predicates into efficient index seeks.
5. **Controlled Escape Hatch:** `IgnoreQueryFilters()` is strictly limited to pre-auth API key lookup (`TenantResolutionMiddleware`) and async worker bootstrap (`DocumentIngestionWorker`), where the worker immediately binds `MutableTenantContext` from the persisted job's `TenantId` before executing domain services.

## Alternatives Considered

| Option | Pros | Cons / Why Rejected |
| --- | --- | --- |
| Manual `.Where(x => x.TenantId == ...)` in services | Explicit per query | Error-prone; a single omission causes cross-tenant leakage. |
| Database-per-tenant | Physical isolation, independent backups | High connection pool fragmentation, migration orchestration complexity, and cost at scale. |
| SQL Server Row-Level Security (RLS) via `SESSION_CONTEXT` | Enforced inside the database engine even for raw SQL | Adds connection-open state management overhead and does not execute in SQLite/InMemory test providers. Can be layered later as defense-in-depth. |

## Consequences

### Positive
- Every LINQ query on `DocIntelDbContext` is automatically tenant-scoped with zero boilerplate in application services.
- Fail-closed defaults protect against accidental unauthenticated background or test execution.
- Integration tests and k6 load tests (`perf/load-test.js`) can deterministically assert zero cross-tenant visibility.

### Trade-offs & Mitigations
- **Raw SQL / Dapper Bypass:** Dapper queries against reporting views (`dbo.vw_TenantUsageSummary`, `dbo.vw_TenantDailyAnalytics`) bypass EF Core filters. **Mitigation:** Every Dapper query must bind `@TenantId` from `_tenantContext.TenantId` after calling `EnsureTenantResolved()`, enforced via code review and integration tests.
- **`IgnoreQueryFilters()` Misuse:** Any careless call disables isolation. **Mitigation:** Restrict usage exclusively to authentication lookup and explicitly scoped worker hydration.
