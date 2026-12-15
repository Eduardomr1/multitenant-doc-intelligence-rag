# DocIntel — Multi-Tenant Document Intelligence & Hybrid RAG Platform

[![CI](https://github.com/Eduardomr1/multitenant-doc-intelligence-rag/actions/workflows/ci.yml/badge.svg)](https://github.com/Eduardomr1/multitenant-doc-intelligence-rag/actions/workflows/ci.yml)
![.NET 9](https://img.shields.io/badge/.NET-9.0-512BD4?logo=dotnet)
![React 19](https://img.shields.io/badge/React-19-61DAFB?logo=react&logoColor=000)
![TypeScript](https://img.shields.io/badge/TypeScript-5.7-3178C6?logo=typescript)
![SQL Server](https://img.shields.io/badge/SQL%20Server-EF%20Core%209%20%2B%20Dapper-CC2927?logo=microsoftsqlserver)

**DocIntel** is an enterprise-grade, multi-tenant Document Intelligence and Hybrid Retrieval-Augmented Generation (RAG) platform built with **.NET 9**, **EF Core 9 + Dapper**, **SQL Server**, and **React 19 + TypeScript**.

It enforces strict tenant isolation via `X-Tenant-Id` resolution and EF Core Global Query Filters, monthly token quotas with RFC 7807 `429 Too Many Requests` responses, and hybrid retrieval combining **dense vector cosine similarity** and **Okapi BM25 lexical ranking** via **Reciprocal Rank Fusion (RRF)** with verifiable page-level citations.

---

## Architecture & Hybrid RAG Pipeline

```mermaid
flowchart LR
    Client["React 19 Web UI / API Client<br/>(X-Tenant-Id Header)"] -->|"REST /api/v1"| MW["TenantResolutionMiddleware"]
    MW -->|"TenantId Context"| Quota["Quota Guard<br/>(MonthlyTokenQuota)"]
    Quota -->|"429 ProblemDetails"| Client

    subgraph Ingestion ["Document Ingestion Pipeline"]
        Ingest["POST /api/v1/documents"] --> Chunker["SemanticChunker<br/>(Overlap + Page & Offset Tracking)"]
        Chunker --> Embed["IEmbeddingProvider<br/>(Local 256-dim Hash / External HTTP)"]
        Embed --> DB[("SQL Server<br/>EF Core 9 Global Query Filters")]
    end

    subgraph Retrieval ["Hybrid RAG Query Pipeline"]
        Query["POST /api/v1/query"] --> QEmbed["Query Embedding + Tokenization"]
        QEmbed --> Vec["Vector Cosine Similarity"]
        QEmbed --> BM25["Okapi BM25 Lexical Ranking"]
        Vec --> RRF["Reciprocal Rank Fusion (k=60)"]
        BM25 --> RRF
        RRF --> Synth["Extractive Synthesis + Verifiable Citations"]
    end

    Quota --> Ingest
    Quota --> Query
    DB --> Vec
    DB --> BM25
    Synth --> Client
    Dapper["Dapper Usage Analytics<br/>(vw_TenantUsageSummary)"] -->|"GET /api/v1/tenants/usage"| Client
    OTel["OpenTelemetry /metrics<br/>(Prometheus Exporter)"]
```

---

## Key Engineering Highlights

- **Strict Multi-Tenant Isolation & Scoped API Keys:** Every `/api/*` request authenticates via `X-Api-Key` (or `Authorization: Bearer <key>`, verified with constant-time SHA-256 comparison against `dbo.TenantApiKeys` with scopes `documents:read`, `documents:write`, `query:run`, `admin:usage`) or optional development fallback via `X-Tenant-Id` (`Authentication:AllowHeaderTenantFallback`). Anti-spoofing checks reject mismatched headers with `403 Forbidden`, and `DocIntelDbContext` enforces EF Core Global Query Filters across `Documents`, `DocumentChunks`, `QueryLogs`, and `TenantApiKeys`.
- **Monthly Token Quotas & RFC 7807 ProblemDetails:** Both ingestion and query paths validate remaining monthly tokens per tenant, returning HTTP `429 Too Many Requests` with structured `ProblemDetails` extensions (`tenantSlug`, `monthlyLimit`, `currentUsage`, `requestedTokens`) and `Retry-After` headers.
- **Pluggable Embedding Providers (`IEmbeddingProvider`):**
  - `DeterministicEmbeddingProvider` (default): 256-dimensional L2-normalized feature-hashing + character trigram embeddings — 100% deterministic and functional locally and in CI with **zero external API keys**.
  - `HttpEmbeddingProvider`: Drop-in HTTP adapter for external OpenAI/Gemini embedding endpoints via `Embeddings:Provider`, `Embeddings:Endpoint`, and `Embeddings:ApiKey`.
- **Hybrid Retrieval (RRF):** Combines dense cosine similarity and Okapi BM25 ($k_1 = 1.5, b = 0.75$) using Reciprocal Rank Fusion ($k = 60$), returning ranked citations with `documentId`, `title`, `pageNumber`, `snippet`, `score`, `vectorScore`, and `bm25Score`.
- **Observability:** OpenTelemetry metrics exposed at `/metrics` in Prometheus format (`docintel.documents.ingested`, `docintel.tokens.consumed`, `docintel.quota.rejections`, `docintel.auth.failures`, `docintel.query.latency_ms`).

---

## REST API Endpoints (`/api/v1`)

All `/api/v1/*` endpoints accept `X-Api-Key` / `Authorization: Bearer <key>` (or `X-Tenant-Id` when `Authentication:AllowHeaderTenantFallback=true`). Seeded dev keys: `di_alpha_full_dev_key_2026`, `di_alpha_read_dev_key_2026` (read-only), `di_beta_full_dev_key_2026`, `di_gamma_full_dev_key_2026`.

| Method | Endpoint | Required Scope | Description |
| --- | --- | --- | --- |
| `POST` | `/api/v1/documents` | `documents:write` | Ingest `text/plain`, `text/markdown`, or `application/json`; supports `Idempotency-Key` replay (`200`), SHA-256 dedup (`409`), and `?async=true` background queue (`202`) |
| `GET` | `/api/v1/documents/{id}/status` | `documents:read` | Poll tenant-isolated ingestion status (`Pending` → `Processing` → `Indexed` / `Failed`) |
| `GET` | `/api/v1/documents` | `documents:read` | List documents scoped to the active tenant |
| `DELETE` | `/api/v1/documents/{id}` | `documents:write` | Delete a tenant-owned document and cascade-remove its chunks |
| `POST` | `/api/v1/query` | `query:run` | Execute hybrid BM25 + vector RRF search and return synthesized answer + citations |
| `GET` | `/api/v1/tenants/usage` | `admin:usage` | Retrieve tenant quota, token consumption, document count, and average query latency |
| `GET` | `/api/v1/audit` | `admin:usage` | Query immutable, tenant-isolated audit trail (`page`, `pageSize`, `action` filter) |
| `GET` | `/api/v1/auth/whoami` | *(authenticated)* | Inspect active tenant slug, auth mode (`api-key` / `header-fallback`), key prefix, and scopes |
| `GET` | `/health` | — | Health check endpoint |
| `GET` | `/metrics` | — | Prometheus metrics scraping endpoint |

---

## Local Quickstart

### 1. Database Setup (SQL Server LocalDB)

Run the idempotent scripts in `database/` against `(localdb)\MSSQLLocalDB`:

```powershell
sqlcmd -S "(localdb)\MSSQLLocalDB" -i database\01_schema.sql -I -b
sqlcmd -S "(localdb)\MSSQLLocalDB" -i database\02_indexes_and_views.sql -I -b
sqlcmd -S "(localdb)\MSSQLLocalDB" -i database\03_seed_data.sql -I -b
sqlcmd -S "(localdb)\MSSQLLocalDB" -i database\04_security_and_audit.sql -I -b
sqlcmd -S "(localdb)\MSSQLLocalDB" -i database\05_async_ingestion.sql -I -b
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

### 4. Full Stack via Docker Compose

```bash
docker compose up --build
```
