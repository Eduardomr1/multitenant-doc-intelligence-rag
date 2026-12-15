import React, { useCallback, useEffect, useState } from 'react';
import { AnalyticsPanel } from './components/AnalyticsPanel';
import { DocumentIngestPanel } from './components/DocumentIngestPanel';
import { QueryConsole } from './components/QueryConsole';
import { QuotaMeter } from './components/QuotaMeter';
import { TenantSelector } from './components/TenantSelector';
import { ApiError, docIntelApi } from './services/docIntelApi';
import type { DocumentSummary, QueryResponse, TenantAnalytics, TenantUsage } from './types/api';

function formatApiError(err: unknown, fallback: string): string {
  if (err instanceof ApiError) {
    if (err.status === 401) return `Authentication Failed (401): ${err.detail}`;
    if (err.status === 403) return `Access Denied (403): ${err.detail}`;
    if (err.status === 409) return `Duplicate Document (409): ${err.detail}`;
    if (err.status === 429) return `Quota Exceeded (429): ${err.detail}`;
    return err.detail || err.message;
  }
  return err instanceof Error ? err.message : fallback;
}

export const App: React.FC = () => {
  const [tenantId, setTenantId] = useState<string>('tenant-alpha');
  const [apiKey, setApiKey] = useState<string>('');
  const [documents, setDocuments] = useState<DocumentSummary[]>([]);
  const [usage, setUsage] = useState<TenantUsage | null>(null);
  const [analytics, setAnalytics] = useState<TenantAnalytics | null>(null);
  const [queryResult, setQueryResult] = useState<QueryResponse | null>(null);
  const [loading, setLoading] = useState<boolean>(false);
  const [submitting, setSubmitting] = useState<boolean>(false);
  const [searching, setSearching] = useState<boolean>(false);
  const [errorBanner, setErrorBanner] = useState<string | null>(null);

  const refreshTenantState = useCallback(async (slug: string, key: string) => {
    setLoading(true);
    setErrorBanner(null);
    const activeKey = key.trim() || undefined;
    try {
      const docs = await docIntelApi.listDocuments(slug, activeKey);
      setDocuments(docs);
      try {
        const [tenantUsage, tenantAnalytics] = await Promise.all([
          docIntelApi.getUsage(slug, activeKey),
          docIntelApi.getAnalytics(slug, activeKey),
        ]);
        setUsage(tenantUsage);
        setAnalytics(tenantAnalytics);
      } catch (usageErr) {
        if (usageErr instanceof ApiError && usageErr.status === 403) {
          setUsage(null);
          setAnalytics(null);
        } else {
          throw usageErr;
        }
      }
    } catch (err) {
      setErrorBanner(formatApiError(err, 'Failed to load tenant workspace.'));
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    setQueryResult(null);
    void refreshTenantState(tenantId, apiKey);
  }, [tenantId, apiKey, refreshTenantState]);

  const handleIngest = async (payload: {
    title: string;
    content: string;
    contentType: string;
    tags?: string[];
    asyncMode?: boolean;
  }) => {
    setSubmitting(true);
    setErrorBanner(null);
    const activeKey = apiKey.trim() || undefined;
    try {
      await docIntelApi.ingestDocument(tenantId, payload, activeKey);
      await refreshTenantState(tenantId, apiKey);
    } catch (err) {
      setErrorBanner(formatApiError(err, 'Ingestion failed.'));
    } finally {
      setSubmitting(false);
    }
  };

  const handleDelete = async (documentId: string) => {
    setErrorBanner(null);
    const activeKey = apiKey.trim() || undefined;
    try {
      await docIntelApi.deleteDocument(tenantId, documentId, activeKey);
      await refreshTenantState(tenantId, apiKey);
    } catch (err) {
      setErrorBanner(formatApiError(err, 'Delete failed.'));
    }
  };

  const handleQuery = async (payload: { query: string; topK: number }) => {
    setSearching(true);
    setErrorBanner(null);
    const activeKey = apiKey.trim() || undefined;
    try {
      const res = await docIntelApi.query(tenantId, payload, activeKey);
      setQueryResult(res);
      try {
        const [updatedUsage, updatedAnalytics] = await Promise.all([
          docIntelApi.getUsage(tenantId, activeKey),
          docIntelApi.getAnalytics(tenantId, activeKey),
        ]);
        setUsage(updatedUsage);
        setAnalytics(updatedAnalytics);
      } catch {
        // Optional when key lacks admin:usage scope
      }
    } catch (err) {
      setErrorBanner(formatApiError(err, 'Query failed.'));
    } finally {
      setSearching(false);
    }
  };

  return (
    <div className="app-shell">
      <header className="topbar">
        <div>
          <h1>DocIntel</h1>
          <p className="subtitle">Multi-Tenant Document Intelligence &amp; Hybrid RAG Platform v2.0</p>
        </div>
        <TenantSelector
          tenantId={tenantId}
          apiKey={apiKey}
          onChange={setTenantId}
          onApiKeyChange={setApiKey}
        />
      </header>

      {errorBanner && (
        <div className="alert-banner" role="alert">
          {errorBanner}
        </div>
      )}

      <main className="layout-grid">
        <div className="left-col">
          <QuotaMeter usage={usage} loading={loading} />
          <DocumentIngestPanel
            documents={documents}
            submitting={submitting}
            onIngest={handleIngest}
            onDelete={handleDelete}
          />
        </div>
        <div className="right-col">
          <QueryConsole
            searching={searching}
            result={queryResult}
            onQuery={handleQuery}
          />
          <AnalyticsPanel
            dailySeries={analytics?.dailySeries ?? []}
            topDocuments={(analytics?.topDocuments ?? []).map((d) => ({
              documentId: d.documentId,
              title: d.title,
              citationCount: d.queryHits,
            }))}
            cacheHitRatePercent={analytics?.cacheHitRatePercent}
          />
        </div>
      </main>
    </div>
  );
};

export default App;
