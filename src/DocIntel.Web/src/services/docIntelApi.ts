import type { ChatMessageItem, ChatSessionDetail, ChatSessionSummary } from '../components/ChatSessionsPanel';
import type { ApiKeySummary, WebhookSummary } from '../components/GovernancePanel';
import type {
  DocumentChunkDetail,
  DocumentStatus,
  DocumentSummary,
  DocumentVersionSummary,
  PiiScanResponse,
  ProblemDetailsError,
  PromptTemplate,
  QueryResponse,
  RagQualityAnalytics,
  TenantAnalytics,
  TenantUsage,
} from '../types/api';

export class ApiError extends Error {
  readonly status: number;
  readonly detail: string;

  constructor(status: number, title: string, detail: string) {
    super(detail || title);
    this.status = status;
    this.detail = detail;
  }
}

const API_BASE = (import.meta.env.VITE_API_BASE_URL as string | undefined) ?? '';

async function requestJson<T>(
  path: string,
  tenantId: string,
  init: RequestInit = {},
  apiKey?: string,
): Promise<T> {
  const headers = new Headers(init.headers);
  const trimmedKey = apiKey?.trim();
  if (trimmedKey) {
    headers.set('X-Api-Key', trimmedKey);
  } else {
    headers.set('X-Tenant-Id', tenantId);
  }

  if (init.body && !headers.has('Content-Type')) {
    headers.set('Content-Type', 'application/json');
  }

  const response = await fetch(`${API_BASE}${path}`, {
    ...init,
    headers,
  });

  if (!response.ok) {
    let title = `HTTP ${response.status}`;
    let detail = response.statusText;
    try {
      const problem = (await response.json()) as ProblemDetailsError;
      if (problem.title) title = problem.title;
      if (problem.detail) detail = problem.detail;
    } catch {
      // Fallback to HTTP status text
    }
    throw new ApiError(response.status, title, detail);
  }

  if (response.status === 204) {
    return undefined as T;
  }

  return (await response.json()) as T;
}

export const docIntelApi = {
  listDocuments(tenantId: string, apiKey?: string): Promise<DocumentSummary[]> {
    return requestJson<DocumentSummary[]>('/api/v1/documents', tenantId, {}, apiKey);
  },

  ingestDocument(
    tenantId: string,
    payload: {
      title: string;
      content: string;
      contentType: string;
      tags?: string[];
      asyncMode?: boolean;
      redactPii?: boolean;
      idempotencyKey?: string;
    },
    apiKey?: string,
  ): Promise<DocumentSummary> {
    const query = payload.asyncMode ? '?async=true' : '';
    const extraHeaders: Record<string, string> = {};
    if (payload.idempotencyKey?.trim()) {
      extraHeaders['Idempotency-Key'] = payload.idempotencyKey.trim();
    }

    return requestJson<DocumentSummary>(
      `/api/v1/documents${query}`,
      tenantId,
      {
        method: 'POST',
        headers: extraHeaders,
        body: JSON.stringify({
          title: payload.title,
          content: payload.content,
          contentType: payload.contentType,
          tags: payload.tags,
          redactPii: payload.redactPii ?? false,
        }),
      },
      apiKey,
    );
  },

  getDocumentStatus(tenantId: string, documentId: string, apiKey?: string): Promise<DocumentStatus> {
    return requestJson<DocumentStatus>(`/api/v1/documents/${documentId}/status`, tenantId, {}, apiKey);
  },

  deleteDocument(tenantId: string, documentId: string, apiKey?: string): Promise<void> {
    return requestJson<void>(
      `/api/v1/documents/${documentId}`,
      tenantId,
      {
        method: 'DELETE',
      },
      apiKey,
    );
  },

  query(
    tenantId: string,
    payload: { query: string; topK: number },
    apiKey?: string,
  ): Promise<QueryResponse> {
    return requestJson<QueryResponse>(
      '/api/v1/query',
      tenantId,
      {
        method: 'POST',
        body: JSON.stringify(payload),
      },
      apiKey,
    );
  },

  getUsage(tenantId: string, apiKey?: string): Promise<TenantUsage> {
    return requestJson<TenantUsage>('/api/v1/tenants/usage', tenantId, {}, apiKey);
  },

  getAnalytics(tenantId: string, apiKey?: string): Promise<TenantAnalytics> {
    return requestJson<TenantAnalytics>('/api/v1/tenants/analytics', tenantId, {}, apiKey);
  },

  listSessions(tenantId: string, apiKey?: string): Promise<ChatSessionSummary[]> {
    return requestJson<ChatSessionSummary[]>('/api/v1/sessions', tenantId, {}, apiKey);
  },

  createSession(tenantId: string, title: string, apiKey?: string): Promise<ChatSessionSummary> {
    return requestJson<ChatSessionSummary>(
      '/api/v1/sessions',
      tenantId,
      { method: 'POST', body: JSON.stringify({ title }) },
      apiKey,
    );
  },

  getSession(tenantId: string, sessionId: string, apiKey?: string): Promise<ChatSessionDetail> {
    return requestJson<ChatSessionDetail>(`/api/v1/sessions/${sessionId}`, tenantId, {}, apiKey);
  },

  sendSessionMessage(
    tenantId: string,
    sessionId: string,
    message: string,
    topK: number,
    apiKey?: string,
  ): Promise<ChatMessageItem> {
    return requestJson<ChatMessageItem>(
      `/api/v1/sessions/${sessionId}/messages`,
      tenantId,
      { method: 'POST', body: JSON.stringify({ message, topK }) },
      apiKey,
    );
  },

  deleteSession(tenantId: string, sessionId: string, apiKey?: string): Promise<void> {
    return requestJson<void>(`/api/v1/sessions/${sessionId}`, tenantId, { method: 'DELETE' }, apiKey);
  },

  listApiKeys(tenantId: string, apiKey?: string): Promise<ApiKeySummary[]> {
    return requestJson<ApiKeySummary[]>('/api/v1/keys', tenantId, {}, apiKey);
  },

  createApiKey(
    tenantId: string,
    payload: { label: string; scopes: string[] },
    apiKey?: string,
  ): Promise<{ key: ApiKeySummary; rawApiKey: string }> {
    return requestJson<{ key: ApiKeySummary; rawApiKey: string }>(
      '/api/v1/keys',
      tenantId,
      { method: 'POST', body: JSON.stringify(payload) },
      apiKey,
    );
  },

  rotateApiKey(
    tenantId: string,
    keyId: string,
    apiKey?: string,
  ): Promise<{ key: ApiKeySummary; rawApiKey: string }> {
    return requestJson<{ key: ApiKeySummary; rawApiKey: string }>(
      `/api/v1/keys/${keyId}/rotate`,
      tenantId,
      { method: 'POST' },
      apiKey,
    );
  },

  revokeApiKey(tenantId: string, keyId: string, apiKey?: string): Promise<void> {
    return requestJson<void>(`/api/v1/keys/${keyId}`, tenantId, { method: 'DELETE' }, apiKey);
  },

  listWebhooks(tenantId: string, apiKey?: string): Promise<WebhookSummary[]> {
    return requestJson<WebhookSummary[]>('/api/v1/webhooks', tenantId, {}, apiKey);
  },

  createWebhook(
    tenantId: string,
    payload: { url: string; events: string[] },
    apiKey?: string,
  ): Promise<{ webhook: WebhookSummary; signingSecret: string }> {
    return requestJson<{ webhook: WebhookSummary; signingSecret: string }>(
      '/api/v1/webhooks',
      tenantId,
      { method: 'POST', body: JSON.stringify(payload) },
      apiKey,
    );
  },

  deleteWebhook(tenantId: string, webhookId: string, apiKey?: string): Promise<void> {
    return requestJson<void>(`/api/v1/webhooks/${webhookId}`, tenantId, { method: 'DELETE' }, apiKey);
  },

  getDocumentVersions(tenantId: string, documentId: string, apiKey?: string): Promise<DocumentVersionSummary[]> {
    return requestJson<DocumentVersionSummary[]>(`/api/v1/documents/${documentId}/versions`, tenantId, {}, apiKey);
  },

  getDocumentChunks(tenantId: string, documentId: string, apiKey?: string): Promise<DocumentChunkDetail[]> {
    return requestJson<DocumentChunkDetail[]>(`/api/v1/documents/${documentId}/chunks`, tenantId, {}, apiKey);
  },

  scanPii(tenantId: string, text: string, apiKey?: string): Promise<PiiScanResponse> {
    return requestJson<PiiScanResponse>(
      '/api/v1/governance/scan-pii',
      tenantId,
      { method: 'POST', body: JSON.stringify({ text }) },
      apiKey,
    );
  },

  submitFeedback(
    tenantId: string,
    payload: { queryLogId: string; rating: 1 | -1; comment?: string },
    apiKey?: string,
  ): Promise<void> {
    return requestJson<void>(
      '/api/v1/feedback',
      tenantId,
      { method: 'POST', body: JSON.stringify(payload) },
      apiKey,
    );
  },

  getRagQualityAnalytics(
    tenantId: string,
    params?: { from?: string; to?: string },
    apiKey?: string,
  ): Promise<RagQualityAnalytics> {
    const query = new URLSearchParams();
    if (params?.from) query.set('from', `${params.from}T00:00:00Z`);
    if (params?.to) query.set('to', `${params.to}T23:59:59Z`);
    const suffix = query.toString() ? `?${query.toString()}` : '';
    return requestJson<RagQualityAnalytics>(
      `/api/v1/analytics/rag-quality${suffix}`,
      tenantId,
      {},
      apiKey,
    );
  },

  listTemplates(tenantId: string, apiKey?: string): Promise<PromptTemplate[]> {
    return requestJson<PromptTemplate[]>('/api/v1/templates', tenantId, {}, apiKey);
  },

  createTemplate(
    tenantId: string,
    payload: {
      name: string;
      templateText: string;
      description?: string;
      defaultTopK?: number;
      defaultTags?: string[];
    },
    apiKey?: string,
  ): Promise<PromptTemplate> {
    return requestJson<PromptTemplate>(
      '/api/v1/templates',
      tenantId,
      { method: 'POST', body: JSON.stringify(payload) },
      apiKey,
    );
  },

  deleteTemplate(tenantId: string, templateId: string, apiKey?: string): Promise<void> {
    return requestJson<void>(
      `/api/v1/templates/${templateId}`,
      tenantId,
      { method: 'DELETE' },
      apiKey,
    );
  },

  executeTemplate(
    tenantId: string,
    templateId: string,
    variables: Record<string, string>,
    apiKey?: string,
  ): Promise<QueryResponse> {
    return requestJson<QueryResponse>(
      `/api/v1/templates/${templateId}/execute`,
      tenantId,
      { method: 'POST', body: JSON.stringify({ variables }) },
      apiKey,
    );
  },
};
