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

- **Strict Multi-Tenant Isolation:** Every request to `/api/*` resolves `X-Tenant-Id` into a scoped `ITenantContext`. `DocIntelDbContext` enforces EF Core Global Query Filters (`HasQueryFilter(e => _tenantContext.IsResolved && e.TenantId == _tenantContext.TenantId)`) across `Documents`, `DocumentChunks`, and `QueryLogs` to prevent cross-tenant data leakage.
- **Monthly Token Quotas & RFC 7807 ProblemDetails:** Both ingestion and query paths validate remaining monthly tokens per tenant, returning HTTP `429 Too Many Requests` with structured `ProblemDetails` extensions (`tenantSlug`, `monthlyLimit`, `currentUsage`, `requestedTokens`) and `Retry-After` headers.
- **Pluggable Embedding Providers (`IEmbeddingProvider`):**
  - `DeterministicEmbeddingProvider` (default): 256-dimensional L2-normalized feature-hashing + character trigram embeddings — 100% deterministic and functional locally and in CI with **zero external API keys**.
  - `HttpEmbeddingProvider`: Drop-in HTTP adapter for external OpenAI/Gemini embedding endpoints via `Embeddings:Provider`, `Embeddings:Endpoint`, and `Embeddings:ApiKey`.
- **Hybrid Retrieval (RRF):** Combines dense cosine similarity and Okapi BM25 ($k_1 = 1.5, b = 0.75$) using Reciprocal Rank Fusion ($k = 60$), returning ranked citations with `documentId`, `title`, `pageNumber`, `snippet`, `score`, `vectorScore`, and `bm25Score`.
- **Observability:** OpenTelemetry metrics exposed at `/metrics` in Prometheus format (`docintel.documents.ingested`, `docintel.tokens.consumed`, `docintel.quota.rejections`, `docintel.query.latency_ms`).

---

## REST API Endpoints (`/api/v1`)

All `/api/v1/*` endpoints require the `X-Tenant-Id` header (seeded tenants: `tenant-alpha`, `tenant-beta`, `tenant-gamma`).

| Method | Endpoint | Description |
| --- | --- | --- |
| `POST` | `/api/v1/documents` | Ingest `text/plain`, `text/markdown`, or `application/json`, chunk, embed, and index |
| `GET` | `/api/v1/documents` | List documents scoped to the active tenant |
| `DELETE` | `/api/v1/documents/{id}` | Delete a tenant-owned document and cascade-remove its chunks |
| `POST` | `/api/v1/query` | Execute hybrid BM25 + vector RRF search and return synthesized answer + citations |
| `GET` | `/api/v1/tenants/usage` | Retrieve tenant quota, token consumption, document count, and average query latency |
| `GET` | `/health` | Health check endpoint |
| `GET` | `/metrics` | Prometheus metrics scraping endpoint |

---

## Local Quickstart

### 1. Database Setup (SQL Server LocalDB)

Run the idempotent scripts in `database/` against `(localdb)\MSSQLLocalDB`:

```powershell
sqlcmd -S "(localdb)\MSSQLLocalDB" -i database\01_schema.sql -I -b
sqlcmd -S "(localdb)\MSSQLLocalDB" -i database\02_indexes_and_views.sql -I -b
sqlcmd -S "(localdb)\MSSQLLocalDB" -i database\03_seed_data.sql -I -b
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
