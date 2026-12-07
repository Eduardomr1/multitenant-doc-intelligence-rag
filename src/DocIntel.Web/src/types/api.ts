export interface DocumentSummary {
  id: string;
  title: string;
  contentType: string;
  tokenCount: number;
  chunkCount: number;
  createdAt: string;
}

export interface Citation {
  documentId: string;
  title: string;
  pageNumber: number;
  chunkIndex: number;
  snippet: string;
  score: number;
  vectorScore: number;
  bm25Score: number;
}

export interface QueryResponse {
  answer: string;
  citations: Citation[];
  tokensConsumed: number;
  latencyMs: number;
  embeddingProvider: string;
}

export interface TenantUsage {
  tenantSlug: string;
  tenantName: string;
  monthlyTokenQuota: number;
  monthlyTokensUsed: number;
  remainingTokens: number;
  utilizationPercent: number;
  quotaResetAt: string;
  documentCount: number;
  totalQueries: number;
  avgQueryLatencyMs: number;
}

export interface ProblemDetailsError {
  status?: number;
  title?: string;
  detail?: string;
}
