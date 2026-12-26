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
  queryLogId?: string | null;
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

export interface DocumentVersionSummary {
  id: string;
  versionNumber: number;
  contentHash: string;
  tokenCount: number;
  chunkCount: number;
  changeSummary?: string | null;
  createdAt: string;
}

export interface DocumentChunkDetail {
  id: string;
  chunkIndex: number;
  pageNumber: number;
  startOffset: number;
  endOffset: number;
  tokenCount: number;
  content: string;
}

export interface PiiScanResponse {
  hadRedactions: boolean;
  totalRedactions: number;
  findings: { category: string; count: number }[];
  redactedPreview: string;
}

export interface TemplateQualityMetric {
  templateId: string;
  templateName: string;
  executionCount: number;
  positiveFeedback: number;
  negativeFeedback: number;
  satisfactionRatePercent: number;
  averageGroundingScore: number;
}

export interface DocumentQualityMetric {
  documentId: string;
  title: string;
  citationCount: number;
  positiveFeedback: number;
  negativeFeedback: number;
  satisfactionRatePercent: number;
}

export interface KnowledgeGap {
  queryText: string;
  occurrenceCount: number;
  negativeFeedbackCount: number;
  averageTopRrfScore: number;
  averageGroundingScore: number;
  reason: string;
  lastAskedAt: string;
}

export interface RagQualityAnalytics {
  tenantSlug: string;
  from?: string | null;
  to?: string | null;
  totalQueries: number;
  totalFeedback: number;
  positiveFeedback: number;
  negativeFeedback: number;
  satisfactionRatePercent: number;
  averageGroundingScore: number;
  averageTopRrfScore: number;
  templateMetrics: TemplateQualityMetric[];
  documentMetrics: DocumentQualityMetric[];
  knowledgeGaps: KnowledgeGap[];
}

export interface PromptTemplate {
  id: string;
  name: string;
  description?: string | null;
  templateText: string;
  variables: string[];
  defaultTopK: number;
  defaultTags?: string[] | null;
  createdAt: string;
  updatedAt: string;
}
