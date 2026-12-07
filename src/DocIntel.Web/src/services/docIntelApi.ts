import type {
  DocumentSummary,
  ProblemDetailsError,
  QueryResponse,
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
): Promise<T> {
  const headers = new Headers(init.headers);
  headers.set('X-Tenant-Id', tenantId);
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
  listDocuments(tenantId: string): Promise<DocumentSummary[]> {
    return requestJson<DocumentSummary[]>('/api/v1/documents', tenantId);
  },

  ingestDocument(
    tenantId: string,
    payload: { title: string; content: string; contentType: string },
  ): Promise<DocumentSummary> {
    return requestJson<DocumentSummary>('/api/v1/documents', tenantId, {
      method: 'POST',
      body: JSON.stringify(payload),
    });
  },

  deleteDocument(tenantId: string, documentId: string): Promise<void> {
    return requestJson<void>(`/api/v1/documents/${documentId}`, tenantId, {
      method: 'DELETE',
    });
  },

  query(
    tenantId: string,
    payload: { query: string; topK: number },
  ): Promise<QueryResponse> {
    return requestJson<QueryResponse>('/api/v1/query', tenantId, {
      method: 'POST',
      body: JSON.stringify(payload),
    });
  },

  getUsage(tenantId: string): Promise<TenantUsage> {
    return requestJson<TenantUsage>('/api/v1/tenants/usage', tenantId);
  },
};
