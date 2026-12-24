# DocIntel v3.0 — Multi-Tenant Document Intelligence, Governance & Hybrid RAG Platform

[![CI](https://github.com/Eduardomr1/multitenant-doc-intelligence-rag/actions/workflows/ci.yml/badge.svg)](https://github.com/Eduardomr1/multitenant-doc-intelligence-rag/actions/workflows/ci.yml)
![.NET 9](https://img.shields.io/badge/.NET-9.0-512BD4?logo=dotnet)
![React 19](https://img.shields.io/badge/React-19-61DAFB?logo=react&logoColor=000)
![TypeScript](https://img.shields.io/badge/TypeScript-5.7-3178C6?logo=typescript)
![SQL Server](https://img.shields.io/badge/SQL%20Server-EF%20Core%209%20%2B%20Dapper-CC2927?logo=microsoftsqlserver)

**DocIntel** is an enterprise-grade, multi-tenant Document Intelligence and Hybrid Retrieval-Augmented Generation (RAG) platform built with **.NET 9**, **EF Core 9 + Dapper**, **SQL Server**, **OpenTelemetry**, and **React 19 + TypeScript**.

It enforces strict tenant isolation via scoped API keys (`X-Api-Key` / `Authorization: Bearer`) and EF Core Global Query Filters, async background ingestion (`Channel<T>`), idempotent replay and SHA-256 deduplication, partitioned per-tenant caching, hybrid retrieval (**dense vector cosine similarity + Okapi BM25 + RRF + heuristic reranking**), SSE streaming answers, multi-turn isolated chat sessions, and an automated 25-query RAG evaluation benchmark in CI.

---

## Architecture & Hybrid RAG Pipeline

```mermaid
flowchart LR
    Client["React 19 Web UI / API Client"] -->|"X-Api-Key / X-Tenant-Id"| Corr["CorrelationId + RateLimiter"]
    Corr --> MW["TenantResolutionMiddleware + RBAC Scopes"]
    MW --> Quota["Quota Guard (429 ProblemDetails)"]

    subgraph Ingestion ["Document Ingestion & Async Queue"]
        Ingest["POST /api/v1/documents & /upload"] --> Parser["CompositeDocumentParser (MD / CSV / TSV / JSON / TXT)"]
        Parser --> Queue["ChannelIngestionQueue + BackgroundService"]
        Queue --> Chunker["SemanticChunker (Overlap + Page & Offset Tracking)"]
        Chunker --> Embed["IEmbeddingProvider (Local 256-dim / Resilient HTTP)"]
        Embed --> DB[("SQL Server + EF Core Global Query Filters")]
    end

    subgraph Retrieval ["Hybrid RAG v2 + SSE Streaming"]
        Query["POST /api/v1/query & /query/stream"] --> Cache["InMemoryTenantCache (O(1) Generation Invalidation)"]
        Cache --> Vec["Vector Cosine Similarity"]
        Cache --> BM25["Okapi BM25 Lexical Ranking"]
        Vec --> RRF["Weighted Reciprocal Rank Fusion (k=60)"]
        BM25 --> RRF
        RRF --> Rerank["HeuristicReranker"]
        Rerank --> Synth["IAnswerSynthesizer (SSE Streaming + Citations)"]
    end

    Quota --> Ingest
    Quota --> Query
    DB --> Vec
    DB --> BM25
    Synth --> Client
    Dapper["Dapper Analytics (vw_TenantUsageSummary & vw_TenantDailyAnalytics)"] --> Client
    OTel["OpenTelemetry Traces & Prometheus /metrics"]
```

---

## Key Engineering Highlights

- **Strict Multi-Tenant Isolation & Scoped API Keys:** Constant-time SHA-256 verification against `dbo.TenantApiKeys` with RBAC scopes (`documents:read`, `documents:write`, `query:run`, `admin:usage`), anti-spoofing cross-header checks (`403 Forbidden`), immutable `dbo.AuditEvents`, and EF Core Global Query Filters across `Documents`, `DocumentChunks`, `QueryLogs`, `TenantApiKeys`, `AuditEvents`, `ChatSessions`, and `ChatMessages`.
- **Async Background Ingestion & Idempotency:** Supports `Idempotency-Key` replay (`200 OK` + `X-Idempotent-Replay: true` without double-charging tokens), SHA-256 content deduplication (`409 Conflict` per tenant), `?async=true` background processing via `System.Threading.Channels` (`202 Accepted` + `GET /api/v1/documents/{id}/status`), and multi-format parsing (Markdown headings, RFC 4180 CSV/TSV, JSON, plain text).
- **Hybrid Retrieval v2, Reranking & Evaluation:** Configurable RRF weights (`vectorWeight`, `bm25Weight`), tag/document pre-filtering, deterministic `HeuristicReranker`, O(1) generation-invalidated `InMemoryTenantCache`, SSE streaming synthesis (`POST /api/v1/query/stream`), and a 25-query deterministic Golden Dataset enforcing `Recall@5 >= 0.85`, `MRR >= 0.75`, and `NDCG@5 >= 0.75` in CI.
- **Governance, PII Redaction & Prompt Safety:** Deterministic `[GeneratedRegex]` + Luhn-verified PII redaction (`Email`, `SSN`, `Credit Card`, `Phone`, `IPv4`, `JWT/Secret`) available as dry-run (`POST /api/v1/governance/scan-pii`) or automatic pre-index sanitization (`redactPii: true`), prompt injection & cross-tenant exfiltration guardrails (`422 Unprocessable Entity` + audit event), immutable document versioning (`PUT /api/v1/documents/{id}` & `/versions`), self-service API key rotation (`/api/v1/keys`), and HMAC-SHA256 timestamped outbound webhooks (`/api/v1/webhooks` with `X-DocIntel-Signature`).
- **Retrieval Intelligence v3:** Deterministic acronym & domain synonym query expansion (`DomainQueryExpander`: `k8s`, `mtls`, `rbac`, `pii`, `sla`, `soc2`, etc.) plus post-synthesis lexical grounding verification (`CitationVerifier` returning `groundingScore` on every query response).
- **Resilience & Observability:** Partitioned sliding-window rate limiting per tenant, exponential-backoff retries with automatic local fallback in `HttpEmbeddingProvider` and `HttpAnswerSynthesizer`, `X-Correlation-Id`, OpenTelemetry tracing (`DocIntel.Rag.Tracing`), Prometheus `/metrics`, Grafana dashboard (`deploy/observability/`), and k6 multi-tenant load testing (`perf/load-test.js`).

---

## REST API Endpoints (`/api/v1`)

Seeded dev API keys: `di_alpha_full_dev_key_2026`, `di_alpha_read_dev_key_2026` (read-only), `di_beta_full_dev_key_2026`, `di_gamma_full_dev_key_2026`.

| Method | Endpoint | Required Scope | Description |
| --- | --- | --- | --- |
| `POST` | `/api/v1/documents` | `documents:write` | Ingest Markdown/CSV/TSV/JSON/text; supports `Idempotency-Key` (`200`), dedup (`409`), tags, and `?async=true` (`202`) |
| `POST` | `/api/v1/documents/upload` | `documents:write` | Multipart file upload with automatic MIME detection and parsing |
| `POST` | `/api/v1/documents/batch` | `documents:write` | Batch ingest up to 25 documents with per-item outcome reporting (`Indexed`, `Duplicate`, `QuotaExceeded`, `Failed`) |
| `GET` | `/api/v1/documents/{id}/chunks` | `documents:read` | Inspect ordered document chunks with page numbers, offsets, and token counts |
| `GET` | `/api/v1/documents` | `documents:read` | List tenant documents with `?tag=`, `?contentType=`, and `?search=` filters |
| `GET` | `/api/v1/documents/{id}/status` | `documents:read` | Poll tenant-isolated ingestion status (`Pending` → `Processing` → `Indexed` / `Failed`) |
| `DELETE` | `/api/v1/documents/{id}` | `documents:write` | Delete a tenant-owned document, cascade chunks, and invalidate tenant cache |
| `PUT` | `/api/v1/documents/{id}` | `documents:write` | Update document content, archive snapshot (`DocumentVersions`), bump version, and re-index |
| `GET` | `/api/v1/documents/{id}/versions` | `documents:read` | Inspect immutable version history for a tenant-owned document |
| `POST` | `/api/v1/governance/scan-pii` | `documents:read` | Dry-run PII & secret scanner returning category counts and redacted preview |
| `GET/POST/DELETE` | `/api/v1/keys` | `admin:usage` | Self-service API key lifecycle (`POST /{id}/rotate` revokes old key atomically) |
| `GET/POST/DELETE` | `/api/v1/webhooks` | `admin:usage` | Register and manage HMAC-SHA256 signed outbound tenant webhooks (`POST /{id}/test` signed ping) |
| `POST` | `/api/v1/query` | `query:run` | Hybrid BM25 + vector RRF + reranker search with verifiable citations |
| `POST` | `/api/v1/query/stream` | `query:run` | Server-Sent Events (`citations`, `delta`, `done`) streaming RAG query |
| `POST/GET/DELETE` | `/api/v1/sessions` | `query:run` | Multi-turn tenant-isolated chat sessions and message history (`POST /{id}/messages`) |
| `GET/POST/DELETE` | `/api/v1/templates` | `documents:write` / `query:run` | Reusable `{{variable}}` tenant prompt templates (`POST /{id}/execute`) |
| `POST/GET` | `/api/v1/feedback` | `query:run` / `admin:usage` | Submit 👍/👎 RAG answer feedback (`POST /`) and satisfaction analytics (`GET /summary`) |
| `GET` | `/api/v1/tenants/usage` | `admin:usage` | Tenant quota, token consumption, document count, and average latency |
| `GET` | `/api/v1/tenants/analytics` | `admin:usage` | Daily usage series, p50/p95 latency percentiles, cache hit rate, and top documents |
| `GET` | `/api/v1/audit` | `admin:usage` | Paginated immutable audit trail (`?page=&pageSize=&action=`) |
| `POST/PATCH/GET` | `/api/v1/admin/tenants` | `admin:usage` | Provision tenants with initial API key, update/reset quota, and export CSV (`/export.csv`) |
| `GET` | `/api/v1/auth/whoami` | *(authenticated)* | Inspect active tenant slug, auth mode, API key prefix, and scopes |
| `GET` | `/health` / `/metrics` | — | Health probe and OpenTelemetry Prometheus metrics endpoint |

---

## Architecture Decision Records (`docs/adr/`)

- [ADR-001: EF Core Global Query Filters for Multi-Tenant Isolation](docs/adr/001-ef-core-global-query-filters.md)
- [ADR-002: Hybrid BM25 + Vector Retrieval with Reciprocal Rank Fusion](docs/adr/002-hybrid-rrf-retrieval.md)
- [ADR-003: Deterministic Local Embeddings for Development and CI](docs/adr/003-deterministic-local-embeddings.md)
- [ADR-004: Tenant-Partitioned Cache with O(1) Generation Invalidation](docs/adr/004-tenant-partitioned-cache.md)
- [ADR-005: Deterministic Luhn-Verified PII Redaction & Prompt Safety Guardrails](docs/adr/005-pii-redaction-and-prompt-safety.md)
- [ADR-006: HMAC-SHA256 Signed Outbound Webhooks & Atomic API Key Rotation](docs/adr/006-hmac-webhooks-and-key-rotation.md)

---

## Local Quickstart

### 1. Database Setup (SQL Server LocalDB)

```powershell
sqlcmd -S "(localdb)\MSSQLLocalDB" -i database\01_schema.sql -I -b
sqlcmd -S "(localdb)\MSSQLLocalDB" -i database\02_indexes_and_views.sql -I -b
sqlcmd -S "(localdb)\MSSQLLocalDB" -i database\03_seed_data.sql -I -b
sqlcmd -S "(localdb)\MSSQLLocalDB" -i database\04_security_and_audit.sql -I -b
sqlcmd -S "(localdb)\MSSQLLocalDB" -i database\05_async_ingestion.sql -I -b
sqlcmd -S "(localdb)\MSSQLLocalDB" -i database\06_metadata_and_chat_sessions.sql -I -b
sqlcmd -S "(localdb)\MSSQLLocalDB" -i database\07_governance_webhooks_and_versions.sql -I -b
sqlcmd -S "(localdb)\MSSQLLocalDB" -i database\08_prompt_templates_and_feedback.sql -I -b
```

### 2. Backend (.NET 9)

```powershell
dotnet build DocIntel.sln --configuration Release
dotnet test DocIntel.sln --configuration Release --no-build
dotnet run --project src/DocIntel.Api/DocIntel.Api.csproj
```

### 3. Frontend (React 19 + Vite)

```powershell
cd src/DocIntel.Web
npm install
npm test
npm run dev
```

### 4. Full Stack + Prometheus Observability via Docker Compose

```bash
docker compose up --build
```

### 5. Multi-Tenant Load Testing (k6)

```bash
k6 run -e BASE_URL=http://localhost:8080 perf/load-test.js
```
