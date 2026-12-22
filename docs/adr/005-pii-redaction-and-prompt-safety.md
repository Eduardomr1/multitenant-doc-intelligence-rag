# ADR-005: Deterministic Pre-Indexing PII Redaction and Prompt Injection Guardrails

- **Status:** Accepted
- **Date:** 2026-12-22
- **Scope:** Ingestion & Query Governance (`DocIntel.Application.Security`, `DocIntel.Domain.Exceptions.UnsafePromptException`, `DocIntel.Infrastructure.Services.RagService`, `DocIntel.Api.Middleware.GlobalExceptionHandler`)

## Context

Enterprise tenants ingest contracts, customer support logs, financial runbooks, and compliance exports into DocIntel. Two governance hazards arise immediately in multi-tenant RAG pipelines:

1. **PII Persistence & Vector Leakage:** Once raw Personally Identifiable Information (email addresses, US SSNs, phone numbers, payment card PANs, or embedded API tokens) is persisted into `dbo.Documents` and `dbo.DocumentChunks`, it propagates into embeddings, hybrid retrieval snippets, and tenant caches. Post-hoc cleanup requires full re-indexing and compliance incident remediation (GDPR, PCI-DSS, HIPAA).
2. **Adversarial Prompt Injection:** Untrusted end-user queries can attempt to override system instructions, exfiltrate hidden prompt templates, smuggle control delimiters (`<|im_start|>`, `### SYSTEM:`), or probe cross-tenant boundaries before or during answer synthesis.

Both controls must execute **deterministically in-process** with sub-millisecond overhead, zero external API dependency in local/CI environments, and complete per-tenant auditability.

## Decision

We enforce two deterministic governance gates at the ingestion and query boundaries:

1. **Pre-Indexing Deterministic PII Redaction (with Luhn Verification):**
   - Execute an ordered, source-generated compiled regex pipeline **prior to** persisting `RawContent`, running `SemanticChunker`, or invoking `IEmbeddingProvider`.
   - Replace sensitive spans with non-reversible, typed placeholders (`[REDACTED_EMAIL]`, `[REDACTED_SSN]`, `[REDACTED_PHONE]`, `[REDACTED_CREDIT_CARD]`, `[REDACTED_SECRET]`) so surrounding prose and token offsets remain searchable without leaking sensitive values.
   - **Luhn Mod-10 Verification for Payment Cards:** Candidate 13–19 digit sequences (optionally separated by spaces or hyphens) are stripped to digits and verified using the **Luhn checksum algorithm** before redaction. Valid PANs are masked; non-Luhn numeric identifiers (invoice IDs, purchase orders, tracking numbers, serial codes) remain intact so enterprise search recall is preserved.
   - **Governance Accounting:** Store per-document counts in `dbo.Documents.PiiRedactedCount`, aggregate tenant-wide totals in `dbo.vw_TenantGovernanceOverview` (`TotalPiiRedactions`), and emit structured `dbo.AuditEvents` entries without logging the redacted plaintext.
2. **Deterministic Prompt Injection Guardrails:**
   - Evaluate every query request (both synchronous `/api/query` and streaming `/api/query/stream`) **before** embedding, retrieval, or LLM synthesis.
   - Apply a weighted rule suite targeting:
     - Instruction-override directives (e.g., *"ignore previous instructions"*, *"disregard system prompt"*)
     - System-prompt and credential exfiltration probes
     - Jailbreak / persona-hijack framing (e.g., *"developer mode"*, *"act as DAN"*)
     - Chat-template and markup delimiter smuggling (`<|im_start|>`, `<|system|>`, `### SYSTEM`)
     - Cross-tenant data access probes attempting to bypass the bound tenant context
   - Aggregate matched rule weights into a bounded `RiskScore` ($[0.0, 1.0]$) alongside `MatchedRules`.
   - **Fail-Closed Rejection:** When a prompt trips the safety threshold, throw `UnsafePromptException(tenantSlug, matchedRules, riskScore)`, persist a `Denied` entry in `dbo.AuditEvents`, record telemetry, and map the exception in `GlobalExceptionHandler` to an RFC 7807 `ProblemDetails` error response without leaking internal rule source or prompt templates.

## Alternatives Considered

| Option | Pros | Cons / Why Rejected |
| --- | --- | --- |
| Redact PII only at query/response time | Preserves original text in storage | Leaves raw PII inside `dbo.Documents`, `dbo.DocumentChunks`, embeddings, and backups—violating data minimization and PCI-DSS scope reduction. |
| Pure regex card matching without Luhn check | Simpler implementation | High false-positive rate on enterprise numeric IDs (invoice numbers, order IDs, timestamps), degrading exact-match retrieval quality. |
| External ML/NER or LLM-as-a-Judge guardrail | Higher coverage on unstructured free text and novel paraphrases | Adds 100–500 ms latency, external API cost, non-deterministic CI failures, and requires sending sensitive tenant text to third-party endpoints. |
| Silent prompt sanitization (strip patterns and proceed) | Avoids surfacing errors to callers | Hides adversarial probes from audit trails and risks partial bypasses; fail-closed rejection is auditable and predictable. |

## Consequences

### Positive
- Raw structured PII never enters `dbo.DocumentChunks`, vector embeddings, or cached query responses.
- Luhn mod-10 verification prevents destructive over-redaction of legitimate business identifiers.
- Deterministic, zero-dependency execution guarantees reproducible unit/integration tests and negligible (< 1 ms) impact on p95 RAG latency.
- Compliance teams gain real-time tenant visibility via `dbo.AuditEvents` and `dbo.vw_TenantGovernanceOverview`.

### Trade-offs & Mitigations
- **Unstructured / Contextual PII (e.g., arbitrary person names or street addresses):** Pattern + checksum redaction focuses on high-confidence structured PII rather than open-vocabulary NER. **Mitigation:** Keep redaction behind a clean service abstraction so regulated deployments can compose an optional local NER/Presidio classifier before `SemanticChunker`.
- **Obfuscated or Multilingual Injection Variants:** Heuristic pattern matching cannot anticipate every novel phrasing. **Mitigation:** Normalize whitespace/casing before evaluation, maintain a regression suite of adversarial prompts, and combine input guardrails with strict grounded-citation synthesis prompts and EF Core tenant isolation (ADR-001).
