import React, { useCallback, useEffect, useRef, useState } from 'react';
import { AnalyticsPanel } from './components/AnalyticsPanel';
import {
  ChatSessionsPanel,
  type ChatSessionDetail,
  type ChatSessionSummary,
} from './components/ChatSessionsPanel';
import { DocumentIngestPanel } from './components/DocumentIngestPanel';
import {
  GovernancePanel,
  type ApiKeySummary,
  type WebhookSummary,
} from './components/GovernancePanel';
import { PiiScannerCard } from './components/PiiScannerCard';
import { PromptTemplatesPanel } from './components/PromptTemplatesPanel';
import { QueryConsole } from './components/QueryConsole';
import { QuotaMeter } from './components/QuotaMeter';
import { RagQualityPanel } from './components/RagQualityPanel';
import { TenantSelector } from './components/TenantSelector';
import { ApiError, docIntelApi } from './services/docIntelApi';
import { streamRagQuery } from './services/sseStreamClient';
import type {
  Citation,
  DocumentSummary,
  PromptTemplate,
  QueryResponse,
  RagQualityAnalytics,
  TenantAnalytics,
  TenantUsage,
} from './types/api';

type WorkspaceTab = 'rag' | 'chat' | 'quality' | 'governance';

function formatApiError(err: unknown, fallback: string): string {
  if (err instanceof ApiError) {
    if (err.status === 401) return `Authentication Failed (401): ${err.detail}`;
    if (err.status === 403) return `Access Denied (403): ${err.detail}`;
    if (err.status === 409) return `Duplicate Document (409): ${err.detail}`;
    if (err.status === 422) return `Safety Guardrail Blocked (422): ${err.detail}`;
    if (err.status === 429) return `Quota Exceeded (429): ${err.detail}`;
    return err.detail || err.message;
  }
  return err instanceof Error ? err.message : fallback;
}

export const App: React.FC = () => {
  const [activeTab, setActiveTab] = useState<WorkspaceTab>('rag');
  const [tenantId, setTenantId] = useState<string>('tenant-alpha');
  const [apiKey, setApiKey] = useState<string>('');
  const [documents, setDocuments] = useState<DocumentSummary[]>([]);
  const [usage, setUsage] = useState<TenantUsage | null>(null);
  const [analytics, setAnalytics] = useState<TenantAnalytics | null>(null);
  const [queryResult, setQueryResult] = useState<QueryResponse | null>(null);
  const [sessions, setSessions] = useState<ChatSessionSummary[]>([]);
  const [activeSession, setActiveSession] = useState<ChatSessionDetail | null>(null);
  const [apiKeys, setApiKeys] = useState<ApiKeySummary[]>([]);
  const [webhooks, setWebhooks] = useState<WebhookSummary[]>([]);
  const [ragQuality, setRagQuality] = useState<RagQualityAnalytics | null>(null);
  const [templates, setTemplates] = useState<PromptTemplate[]>([]);
  const [qualityFromDate, setQualityFromDate] = useState<string>('');
  const [qualityToDate, setQualityToDate] = useState<string>('');
  const [executingTemplateId, setExecutingTemplateId] = useState<string | null>(null);
  const [templateExecutionResult, setTemplateExecutionResult] = useState<QueryResponse | null>(null);
  const [newlyCreatedRawKey, setNewlyCreatedRawKey] = useState<string | null>(null);
  const [loading, setLoading] = useState<boolean>(false);
  const [submitting, setSubmitting] = useState<boolean>(false);
  const [searching, setSearching] = useState<boolean>(false);
  const [streaming, setStreaming] = useState<boolean>(false);
  const [sendingChat, setSendingChat] = useState<boolean>(false);
  const [errorBanner, setErrorBanner] = useState<string | null>(null);
  const streamAbortRef = useRef<AbortController | null>(null);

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

  const refreshChatSessions = useCallback(async (slug: string, key: string) => {
    const activeKey = key.trim() || undefined;
    try {
      const list = await docIntelApi.listSessions(slug, activeKey);
      setSessions(list);
    } catch (err) {
      setErrorBanner(formatApiError(err, 'Failed to load chat sessions.'));
    }
  }, []);

  const refreshGovernance = useCallback(async (slug: string, key: string) => {
    const activeKey = key.trim() || undefined;
    try {
      const [keys, hooks] = await Promise.all([
        docIntelApi.listApiKeys(slug, activeKey),
        docIntelApi.listWebhooks(slug, activeKey),
      ]);
      setApiKeys(keys);
      setWebhooks(hooks);
    } catch (err) {
      setErrorBanner(formatApiError(err, 'Failed to load governance settings.'));
    }
  }, []);

  const refreshQualityAndTemplates = useCallback(
    async (slug: string, key: string, from: string, to: string) => {
      const activeKey = key.trim() || undefined;
      try {
        const [qualityReport, templateList] = await Promise.all([
          docIntelApi.getRagQualityAnalytics(
            slug,
            { from: from || undefined, to: to || undefined },
            activeKey,
          ),
          docIntelApi.listTemplates(slug, activeKey),
        ]);
        setRagQuality(qualityReport);
        setTemplates(templateList);
      } catch (err) {
        setErrorBanner(formatApiError(err, 'Failed to load RAG quality analytics and templates.'));
      }
    },
    [],
  );

  useEffect(() => {
    streamAbortRef.current?.abort();
    setQueryResult(null);
    setActiveSession(null);
    setTemplateExecutionResult(null);
    setNewlyCreatedRawKey(null);
    void refreshTenantState(tenantId, apiKey);
  }, [tenantId, apiKey, refreshTenantState]);

  useEffect(() => {
    if (activeTab === 'chat') {
      void refreshChatSessions(tenantId, apiKey);
    } else if (activeTab === 'quality') {
      void refreshQualityAndTemplates(tenantId, apiKey, qualityFromDate, qualityToDate);
    } else if (activeTab === 'governance') {
      void refreshGovernance(tenantId, apiKey);
    }
  }, [
    activeTab,
    tenantId,
    apiKey,
    qualityFromDate,
    qualityToDate,
    refreshChatSessions,
    refreshQualityAndTemplates,
    refreshGovernance,
  ]);

  const handleIngest = async (payload: {
    title: string;
    content: string;
    contentType: string;
    tags?: string[];
    asyncMode?: boolean;
    redactPii?: boolean;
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

  const handleQuery = async (payload: { query: string; topK: number; useStream: boolean }) => {
    setSearching(true);
    setErrorBanner(null);
    const activeKey = apiKey.trim() || undefined;

    if (payload.useStream) {
      streamAbortRef.current?.abort();
      const controller = new AbortController();
      streamAbortRef.current = controller;
      setStreaming(true);

      let streamedAnswer = '';
      let streamedCitations: Citation[] = [];
      setQueryResult({
        answer: '',
        citations: [],
        tokensConsumed: 0,
        latencyMs: 0,
        embeddingProvider: 'streaming...',
      });

      try {
        await streamRagQuery(
          {
            tenantId,
            apiKey: activeKey,
            query: payload.query,
            topK: payload.topK,
            signal: controller.signal,
          },
          {
            onCitations: (citations) => {
              streamedCitations = citations;
              setQueryResult((prev) => ({
                answer: prev?.answer ?? '',
                citations,
                tokensConsumed: prev?.tokensConsumed ?? 0,
                latencyMs: prev?.latencyMs ?? 0,
                embeddingProvider: prev?.embeddingProvider ?? 'streaming...',
              }));
            },
            onDelta: (delta) => {
              streamedAnswer += delta;
              setQueryResult((prev) => ({
                answer: streamedAnswer,
                citations: prev?.citations ?? streamedCitations,
                tokensConsumed: prev?.tokensConsumed ?? 0,
                latencyMs: prev?.latencyMs ?? 0,
                embeddingProvider: prev?.embeddingProvider ?? 'streaming...',
              }));
            },
            onDone: (done) => {
              setQueryResult({
                answer: streamedAnswer,
                citations: streamedCitations,
                tokensConsumed: done.tokensConsumed,
                latencyMs: done.latencyMs,
                embeddingProvider: done.embeddingProvider,
              });
            },
          },
        );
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
        if (!(err instanceof DOMException && err.name === 'AbortError')) {
          setErrorBanner(formatApiError(err, 'Streaming query failed.'));
        }
      } finally {
        setStreaming(false);
        setSearching(false);
      }
      return;
    }

    try {
      const res = await docIntelApi.query(tenantId, { query: payload.query, topK: payload.topK }, activeKey);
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

  const activeKey = apiKey.trim() || undefined;

  return (
    <div className="app-shell">
      <header className="topbar">
        <div>
          <h1>DocIntel</h1>
          <p className="subtitle">Multi-Tenant Document Intelligence &amp; Hybrid RAG Platform v3.1</p>
        </div>
        <TenantSelector
          tenantId={tenantId}
          apiKey={apiKey}
          onChange={setTenantId}
          onApiKeyChange={setApiKey}
        />
      </header>

      <nav className="workspace-tabs" aria-label="Workspace sections">
        <button
          type="button"
          className={`tab-btn ${activeTab === 'rag' ? 'active' : ''}`}
          onClick={() => setActiveTab('rag')}
        >
          Search &amp; RAG
        </button>
        <button
          type="button"
          className={`tab-btn ${activeTab === 'chat' ? 'active' : ''}`}
          onClick={() => setActiveTab('chat')}
        >
          Multi-Turn Chat
        </button>
        <button
          type="button"
          className={`tab-btn ${activeTab === 'quality' ? 'active' : ''}`}
          onClick={() => setActiveTab('quality')}
        >
          Quality &amp; Templates
        </button>
        <button
          type="button"
          className={`tab-btn ${activeTab === 'governance' ? 'active' : ''}`}
          onClick={() => setActiveTab('governance')}
        >
          Governance &amp; Keys
        </button>
      </nav>

      {errorBanner && (
        <div className="alert-banner" role="alert">
          {errorBanner}
        </div>
      )}

      {activeTab === 'rag' && (
        <main className="layout-grid">
          <div className="left-col">
            <QuotaMeter usage={usage} loading={loading} />
            <DocumentIngestPanel
              documents={documents}
              submitting={submitting}
              onIngest={handleIngest}
              onDelete={handleDelete}
              onInspectDocument={async (documentId) => {
                const [versions, chunks] = await Promise.all([
                  docIntelApi.getDocumentVersions(tenantId, documentId, activeKey),
                  docIntelApi.getDocumentChunks(tenantId, documentId, activeKey),
                ]);
                return { versions, chunks };
              }}
            />
          </div>
          <div className="right-col">
            <QueryConsole
              searching={searching}
              streaming={streaming}
              result={queryResult}
              onQuery={handleQuery}
              onCancelStream={() => streamAbortRef.current?.abort()}
              onSubmitFeedback={async (queryLogId, rating) => {
                try {
                  await docIntelApi.submitFeedback(tenantId, { queryLogId, rating }, activeKey);
                } catch (err) {
                  setErrorBanner(formatApiError(err, 'Failed to submit feedback.'));
                }
              }}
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
      )}

      {activeTab === 'chat' && (
        <main>
          <ChatSessionsPanel
            sessions={sessions}
            activeSession={activeSession}
            loading={loading}
            sending={sendingChat}
            onSelectSession={async (sessionId) => {
              try {
                const detail = await docIntelApi.getSession(tenantId, sessionId, activeKey);
                setActiveSession(detail);
              } catch (err) {
                setErrorBanner(formatApiError(err, 'Failed to load session.'));
              }
            }}
            onCreateSession={async (title) => {
              try {
                const created = await docIntelApi.createSession(tenantId, title, activeKey);
                await refreshChatSessions(tenantId, apiKey);
                const detail = await docIntelApi.getSession(tenantId, created.id, activeKey);
                setActiveSession(detail);
              } catch (err) {
                setErrorBanner(formatApiError(err, 'Failed to create session.'));
              }
            }}
            onDeleteSession={async (sessionId) => {
              try {
                await docIntelApi.deleteSession(tenantId, sessionId, activeKey);
                if (activeSession?.id === sessionId) setActiveSession(null);
                await refreshChatSessions(tenantId, apiKey);
              } catch (err) {
                setErrorBanner(formatApiError(err, 'Failed to delete session.'));
              }
            }}
            onSendMessage={async (sessionId, content, topK) => {
              setSendingChat(true);
              try {
                await docIntelApi.sendSessionMessage(tenantId, sessionId, content, topK, activeKey);
                const detail = await docIntelApi.getSession(tenantId, sessionId, activeKey);
                setActiveSession(detail);
              } catch (err) {
                setErrorBanner(formatApiError(err, 'Failed to send message.'));
              } finally {
                setSendingChat(false);
              }
            }}
          />
        </main>
      )}

      {activeTab === 'quality' && (
        <main className="stack">
          <RagQualityPanel
            analytics={ragQuality}
            loading={loading}
            fromDate={qualityFromDate}
            toDate={qualityToDate}
            onDateRangeChange={(from, to) => {
              setQualityFromDate(from);
              setQualityToDate(to);
            }}
          />
          <PromptTemplatesPanel
            templates={templates}
            loading={loading}
            executingId={executingTemplateId}
            lastResult={templateExecutionResult}
            onCreateTemplate={async (payload) => {
              try {
                await docIntelApi.createTemplate(tenantId, payload, activeKey);
                await refreshQualityAndTemplates(tenantId, apiKey, qualityFromDate, qualityToDate);
              } catch (err) {
                setErrorBanner(formatApiError(err, 'Failed to create prompt template.'));
              }
            }}
            onDeleteTemplate={async (templateId) => {
              try {
                await docIntelApi.deleteTemplate(tenantId, templateId, activeKey);
                await refreshQualityAndTemplates(tenantId, apiKey, qualityFromDate, qualityToDate);
              } catch (err) {
                setErrorBanner(formatApiError(err, 'Failed to delete prompt template.'));
              }
            }}
            onExecuteTemplate={async (templateId, variables) => {
              setExecutingTemplateId(templateId);
              setErrorBanner(null);
              try {
                const res = await docIntelApi.executeTemplate(tenantId, templateId, variables, activeKey);
                setTemplateExecutionResult(res);
                await refreshQualityAndTemplates(tenantId, apiKey, qualityFromDate, qualityToDate);
              } catch (err) {
                setErrorBanner(formatApiError(err, 'Failed to execute prompt template.'));
              } finally {
                setExecutingTemplateId(null);
              }
            }}
          />
        </main>
      )}

      {activeTab === 'governance' && (
        <main className="stack">
          <PiiScannerCard
            onScan={(text) => docIntelApi.scanPii(tenantId, text, activeKey)}
          />
          <GovernancePanel
            apiKeys={apiKeys}
            webhooks={webhooks}
            newlyCreatedRawKey={newlyCreatedRawKey}
            loading={loading}
            onDismissRawKey={() => setNewlyCreatedRawKey(null)}
            onCreateApiKey={async (payload) => {
              try {
                const created = await docIntelApi.createApiKey(tenantId, payload, activeKey);
                setNewlyCreatedRawKey(created.rawApiKey);
                await refreshGovernance(tenantId, apiKey);
              } catch (err) {
                setErrorBanner(formatApiError(err, 'Failed to create API key.'));
              }
            }}
            onRotateApiKey={async (keyId) => {
              try {
                const rotated = await docIntelApi.rotateApiKey(tenantId, keyId, activeKey);
                setNewlyCreatedRawKey(rotated.rawApiKey);
                await refreshGovernance(tenantId, apiKey);
              } catch (err) {
                setErrorBanner(formatApiError(err, 'Failed to rotate API key.'));
              }
            }}
            onRevokeApiKey={async (keyId) => {
              try {
                await docIntelApi.revokeApiKey(tenantId, keyId, activeKey);
                await refreshGovernance(tenantId, apiKey);
              } catch (err) {
                setErrorBanner(formatApiError(err, 'Failed to revoke API key.'));
              }
            }}
            onCreateWebhook={async (payload) => {
              try {
                await docIntelApi.createWebhook(tenantId, payload, activeKey);
                await refreshGovernance(tenantId, apiKey);
              } catch (err) {
                setErrorBanner(formatApiError(err, 'Failed to create webhook.'));
              }
            }}
            onDeleteWebhook={async (webhookId) => {
              try {
                await docIntelApi.deleteWebhook(tenantId, webhookId, activeKey);
                await refreshGovernance(tenantId, apiKey);
              } catch (err) {
                setErrorBanner(formatApiError(err, 'Failed to delete webhook.'));
              }
            }}
          />
        </main>
      )}
    </div>
  );
};

export default App;
