# ADR-006: HMAC-SHA256 Signed Tenant Webhooks and Atomic API Key Rotation

- **Status:** Accepted
- **Date:** 2026-12-22
- **Scope:** Outbound Event Delivery & Credential Lifecycle (`dbo.TenantWebhooks`, `dbo.TenantApiKeys`, `DocIntel.Application.Security.ApiKeyHasher`, `DocIntel.Api.Middleware.TenantResolutionMiddleware`)

## Context

Production multi-tenant deployments require secure automation and credential hygiene beyond static API keys:

1. **Authenticated Event Notifications:** Enterprise consumers (SIEM pipelines, workflow engines, ChatOps bots) need asynchronous notifications when documents are indexed, versioned, fail ingestion, or breach token quotas—without continuous HTTP polling. Unsigned webhooks allow forged event injection, while signatures without timestamps remain vulnerable to capture-and-replay attacks.
2. **Zero-Downtime API Key Rotation:** Compliance frameworks (SOC 2 Type II, ISO 27001, PCI-DSS) require routine key rotation and rapid incident revocation. Deleting an active key before distributing a replacement causes immediate outages, whereas creating a new key manually without atomically revoking or expiring the old key leaves stale credentials active indefinitely.

## Decision

We standardize tenant webhook signing using **timestamped HMAC-SHA256** and enforce **atomic API key rotation** backed by SQL Server governance tables:

1. **Tenant-Scoped Webhook Subscriptions (`dbo.TenantWebhooks`):**
   - Persist per-tenant webhook subscriptions (`TenantId`, `Url`, `Secret`, `EventsCsv`, `IsActive`, `FailureCount`, `LastTriggeredAt`, `CreatedAt`) protected by EF Core Global Query Filters (ADR-001) and indexed via `IX_TenantWebhooks_TenantId_IsActive`.
   - Filter outbound deliveries strictly against the subscription's `EventsCsv` allowlist (e.g., `document.indexed`, `document.failed`, `document.versioned`, `quota.exceeded`) and validate endpoint URIs before registration.
2. **Timestamped HMAC-SHA256 Webhook Signing (`X-DocIntel-Signature`):**
   - Compute a keyed digest over the Unix epoch timestamp (seconds) concatenated with a literal period and the exact UTF-8 JSON request payload:
     ```text
     signed_payload = "{unix_timestamp}.{raw_json_body}"
     v1             = lowercase_hex(HMAC-SHA256(secret, signed_payload))
     ```
   - Send the signature on every outbound delivery using:
     ```http
     X-DocIntel-Signature: t={unix_timestamp},v1={v1}
     ```
   - Receivers verify integrity by recomputing `v1` using their shared secret, comparing bytes in constant time (`CryptographicOperations.FixedTimeEquals`), and rejecting timestamps outside a replay tolerance window (recommended **±300 seconds**).
   - **Delivery Isolation & Failure Tracking:** Dispatch webhook HTTP calls outside core database transactions with bounded timeouts, increment `FailureCount` and stamp `LastTriggeredAt` per attempt, and deactivate chronically failing endpoints (`IsActive = 0`) after exceeding the retry threshold so misbehaving receivers cannot degrade RAG availability.
3. **Atomic API Key Rotation (`dbo.TenantApiKeys`):**
   - Execute rotation as a **single atomic persistence unit** within the active tenant scope:
     1. Generate a cryptographically random replacement key via `RandomNumberGenerator`, extract its non-secret `KeyPrefix`, hash it via `ApiKeyHasher.ComputeHash` (SHA-256 hex), and inherit the source key's `Scopes` and `Label` metadata.
     2. In the same atomic write, either **revoke immediately** (`IsActive = false`) or assign a bounded **grace-period expiry** (`ExpiresAt = utcNow + graceWindow`) on the superseded key to enable zero-downtime rolling secret updates across distributed callers.
     3. Reveal the new raw key **once** in the HTTP response (never persisted in plaintext or retrievable afterward) and append a tenant-scoped `AuditEvent` (`apikey.rotated`) recording both key identifiers/prefixes.
   - Because `TenantResolutionMiddleware` verifies keys on every `/api/*` request using `ApiKeyHasher.VerifyConstantTime`, `IsActive`, and `IsExpired(utcNow)`, immediate revocations and grace-window expirations take effect deterministically without restarting API nodes.
   - Operational governance metrics (`ActiveApiKeyCount`, `ActiveWebhookCount`) are exposed per tenant through `dbo.vw_TenantGovernanceOverview`.

## Alternatives Considered

| Option | Pros | Cons / Why Rejected |
| --- | --- | --- |
| Unsigned webhooks or static `X-Webhook-Token` header | Trivial receiver parsing | Fails to bind payload integrity; a leaked or intercepted token permits arbitrary event forgery. |
| Body-only HMAC (`HMAC-SHA256(secret, body)`) | Verifies payload integrity | Vulnerable to indefinite replay attacks if an encrypted session or log captures a valid request. |
| Synchronous webhook HTTP POST inside DB transaction | Simple flow control | Holds SQL locks during third-party network I/O and turns downstream outages into ingestion failures. |
| Non-atomic two-step rotation (create key, then revoke separately) | Fewer endpoints | Partial failure leaves duplicate credentials indefinitely active or causes unintended client lockout. |
| Reversible encryption of API keys in SQL Server | Allows re-displaying keys in admin UI | Expands blast radius of database read compromises compared to one-way SHA-256 hashing. |

## Consequences

### Positive
- Outbound webhooks are tamper-evident and replay-resistant using the widely adopted `t=...,v1=...` HMAC-SHA256 convention.
- Atomic key rotation supports both emergency instant cutover and zero-downtime grace-window rollouts with immutable audit trails.
- `dbo.vw_TenantGovernanceOverview` gives administrators a single SQL-backed snapshot of active credentials and webhook integrations per tenant.

### Trade-offs & Mitigations
- **Webhook Secrets Stored in Recoverable Form:** Computing outbound HMAC signatures requires the dispatcher to read `dbo.TenantWebhooks.Secret` (unlike one-way hashed API keys). **Mitigation:** Never expose `Secret` on list/query endpoints after creation, restrict database access via least privilege, and wrap secrets with envelope encryption (ASP.NET Core Data Protection / KMS) in production.
- **At-Least-Once Delivery Semantics:** Retries on transient network errors can deliver duplicate events. **Mitigation:** Include a unique event identifier and timestamp in every payload so receivers can handle deliveries idempotently.
- **Clock Skew on Replay Validation:** Aggressive timestamp tolerances can reject valid deliveries if receiver clocks drift. **Mitigation:** Standardize on UTC Unix epoch seconds with NTP synchronization and a default ±300-second tolerance window.
