export interface DocumentSummary {
  id: string;
  title: string;
  contentType: string;
  tokenCount: number;
  chunkCount: number;
  createdAt: string;
  status?: string;
  processedAt?: string | null;
  tags?: string[] | null;
  category?: string | null;
  version?: number;
  piiRedactedCount?: number;
}

export interface TenantAnalytics {
  tenantSlug: string;
  p50LatencyMs: number;
  p95LatencyMs: number;
  cacheHitRatePercent: number;
  dailySeries: {
    date: string;
    queryCount: number;
    tokensConsumed: number;
    avgLatencyMs: number;
  }[];
  topDocuments: {
    documentId: string;
    title: string;
    queryHits: number;
  }[];
}

export interface DocumentStatus {
  id: string;
  title: string;
  status: string;
  chunkCount: number;
  tokenCount: number;
  errorMessage?: string | null;
  createdAt: string;
  processedAt?: string | null;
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
  groundingScore?: number;
  expandedTerms?: string[] | null;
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
