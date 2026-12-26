# DocIntel

DocIntel is a multi-tenant enterprise document intelligence and Retrieval-Augmented Generation (RAG) platform that ingests, indexes, and answers questions over isolated organizational corpora with verifiable citations and governance controls.

## Language

### Multi-Tenancy & Isolation

**Tenant**:
An isolated customer organization with its own **Document** corpus, **Token Quota**, **Prompt Template** library, credentials, and operational analytics. Every piece of stored knowledge and telemetry belongs to exactly one **Tenant** and is never visible to another.
_Avoid_: Account, workspace, customer, org

**Token Quota**:
The monthly ceiling on query and synthesis tokens allocated to a **Tenant**, tracked against current usage until the scheduled reset date.
_Avoid_: Usage limit, credit balance, rate limit

**Tenant Cache Key**:
A tenant-scoped identifier that partitions cached retrieval and answer entries by **Tenant** and monotonic cache generation so corpus mutations invalidate only that **Tenant**'s stale entries.
_Avoid_: Global cache key, query cache entry

### Document Ingestion & Retrieval

**Document**:
A source artifact uploaded by a **Tenant** (plain text, Markdown, CSV, or JSON) that is normalized, optionally scrubbed with **PII Redaction Masks**, and split into **Document Chunks** for retrieval.
_Avoid_: File, upload, record

**Document Version**:
An immutable historical snapshot of a **Document** created when a **Tenant** replaces or updates its content while preserving prior revisions for auditability.
_Avoid_: Revision, backup, copy

**Document Chunk**:
A contiguous, semantically bounded segment of a **Document** paired with its page number, sequence index, and vector representation used as the atomic unit of retrieval.
_Avoid_: Passage, slice, snippet, fragment

**Hybrid RRF Score**:
The combined relevance rank of a **Document Chunk** produced by fusing its dense vector similarity rank and its lexical term-matching rank through Reciprocal Rank Fusion.
_Avoid_: Relevance score, similarity score, match percentage

### Grounded Synthesis & Quality

**Citation Span**:
An attributable passage from a **Document Chunk** attached to a synthesized answer, carrying its source **Document**, page number, chunk position, and **Hybrid RRF Score**.
_Avoid_: Reference, footnote, source link

**Grounding Score**:
The proportion of substantive claim sentences in a synthesized answer that are supported by the retrieved **Citation Spans** belonging to the active **Tenant**.
_Avoid_: Confidence score, accuracy score, hallucination score

**Prompt Template**:
A reusable, parameterized question blueprint owned by a **Tenant** with named placeholders and default retrieval settings that standardizes recurring analytical workflows.
_Avoid_: Macro, saved search, prompt preset

**Query Log**:
An immutable operational record of a **Tenant**'s executed question, capturing latency, token consumption, result count, and serving as the anchor for **Answer Feedback**.
_Avoid_: Search history, audit entry, query trace

**Answer Feedback**:
An explicit positive or negative usefulness rating—optionally accompanied by a comment—submitted by a **Tenant** user against a specific **Query Log**.
_Avoid_: Vote, thumbs up/down, review

**Knowledge Gap**:
A recurring pattern of unanswered questions, low retrieval relevance, low **Grounding Score**, or negative **Answer Feedback** indicating missing, outdated, or unclear coverage in a **Tenant**'s corpus.
_Avoid_: Missing doc, search miss, blind spot

**Chat Session**:
A multi-turn conversational thread scoped to a **Tenant** in which follow-up questions inherit prior context and persist grounded answers with their **Citation Spans**.
_Avoid_: Conversation, thread, channel

### Governance & Security

**PII Redaction Mask**:
A deterministic, non-reversible typed placeholder substituted in place of detected sensitive personal data (such as email addresses, payment cards, phone numbers, or secrets) prior to indexing a **Document**.
_Avoid_: Sanitization tag, anonymized token, redacted field

**Prompt Safety Guardrail**:
A fail-closed pre-retrieval inspection that blocks adversarial instruction overrides, credential exfiltration probes, and cross-tenant boundary probing before a query reaches retrieval or synthesis.
_Avoid_: Content filter, moderation check, firewall

**Tenant API Key**:
A scoped, revocable bearer credential issued to a **Tenant** that authenticates requests and supports atomic rotation with optional grace-period expiration.
_Avoid_: Access token, secret key, auth header

**Webhook Signing Key**:
A shared per-subscription secret owned by a **Tenant** used to sign outbound event payloads with a timestamped cryptographic digest so receivers can verify authenticity and prevent replay attacks.
_Avoid_: Webhook token, callback secret, API secret
