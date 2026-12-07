import React, { useCallback, useEffect, useState } from 'react';
import { DocumentIngestPanel } from './components/DocumentIngestPanel';
import { QueryConsole } from './components/QueryConsole';
import { QuotaMeter } from './components/QuotaMeter';
import { TenantSelector } from './components/TenantSelector';
import { ApiError, docIntelApi } from './services/docIntelApi';
import type { DocumentSummary, QueryResponse, TenantUsage } from './types/api';

export const App: React.FC = () => {
  const [tenantId, setTenantId] = useState<string>('tenant-alpha');
  const [documents, setDocuments] = useState<DocumentSummary[]>([]);
  const [usage, setUsage] = useState<TenantUsage | null>(null);
  const [queryResult, setQueryResult] = useState<QueryResponse | null>(null);
  const [loading, setLoading] = useState<boolean>(false);
  const [submitting, setSubmitting] = useState<boolean>(false);
  const [searching, setSearching] = useState<boolean>(false);
  const [errorBanner, setErrorBanner] = useState<string | null>(null);

  const refreshTenantState = useCallback(async (slug: string) => {
    setLoading(true);
    setErrorBanner(null);
    try {
      const [docs, tenantUsage] = await Promise.all([
        docIntelApi.listDocuments(slug),
        docIntelApi.getUsage(slug),
      ]);
      setDocuments(docs);
      setUsage(tenantUsage);
    } catch (err) {
      setErrorBanner(err instanceof Error ? err.message : 'Failed to load tenant workspace.');
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    setQueryResult(null);
    void refreshTenantState(tenantId);
  }, [tenantId, refreshTenantState]);

  const handleIngest = async (payload: { title: string; content: string; contentType: string }) => {
    setSubmitting(true);
    setErrorBanner(null);
    try {
      await docIntelApi.ingestDocument(tenantId, payload);
      await refreshTenantState(tenantId);
    } catch (err) {
      if (err instanceof ApiError && err.status === 429) {
        setErrorBanner(`Quota Exceeded (429): ${err.detail}`);
      } else {
        setErrorBanner(err instanceof Error ? err.message : 'Ingestion failed.');
      }
    } finally {
      setSubmitting(false);
    }
  };

  const handleDelete = async (documentId: string) => {
    setErrorBanner(null);
    try {
      await docIntelApi.deleteDocument(tenantId, documentId);
      await refreshTenantState(tenantId);
    } catch (err) {
      setErrorBanner(err instanceof Error ? err.message : 'Delete failed.');
    }
  };

  const handleQuery = async (payload: { query: string; topK: number }) => {
    setSearching(true);
    setErrorBanner(null);
    try {
      const res = await docIntelApi.query(tenantId, payload);
      setQueryResult(res);
      const updatedUsage = await docIntelApi.getUsage(tenantId);
      setUsage(updatedUsage);
    } catch (err) {
      if (err instanceof ApiError && err.status === 429) {
        setErrorBanner(`Quota Exceeded (429): ${err.detail}`);
      } else {
        setErrorBanner(err instanceof Error ? err.message : 'Query failed.');
      }
    } finally {
      setSearching(false);
    }
  };

  return (
    <div className="app-shell">
      <header className="topbar">
        <div>
          <h1>DocIntel</h1>
          <p className="subtitle">Multi-Tenant Document Intelligence &amp; Hybrid RAG Platform</p>
        </div>
        <TenantSelector tenantId={tenantId} onChange={setTenantId} />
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
        </div>
      </main>
    </div>
  );
};

export default App;
