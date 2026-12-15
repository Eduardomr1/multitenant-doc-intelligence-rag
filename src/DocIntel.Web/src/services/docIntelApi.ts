import type {
  DocumentStatus,
  DocumentSummary,
  ProblemDetailsError,
  QueryResponse,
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
};
