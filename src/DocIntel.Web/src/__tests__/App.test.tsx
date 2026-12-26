import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import App from '../App';
import { ApiError, docIntelApi } from '../services/docIntelApi';

vi.mock('../services/docIntelApi', async () => {
  const actual = await vi.importActual<typeof import('../services/docIntelApi')>('../services/docIntelApi');
  return {
    ...actual,
    docIntelApi: {
      listDocuments: vi.fn(),
      ingestDocument: vi.fn(),
      deleteDocument: vi.fn(),
      query: vi.fn(),
      getUsage: vi.fn(),
      getAnalytics: vi.fn(),
      listSessions: vi.fn().mockResolvedValue([]),
      createSession: vi.fn(),
      getSession: vi.fn(),
      sendSessionMessage: vi.fn(),
      deleteSession: vi.fn(),
      listApiKeys: vi.fn().mockResolvedValue([]),
      createApiKey: vi.fn(),
      rotateApiKey: vi.fn(),
      revokeApiKey: vi.fn(),
      listWebhooks: vi.fn().mockResolvedValue([]),
      createWebhook: vi.fn(),
      deleteWebhook: vi.fn(),
      getDocumentVersions: vi.fn().mockResolvedValue([
        {
          id: 'ver-1',
          versionNumber: 1,
          contentHash: 'abc123',
          tokenCount: 120,
          chunkCount: 2,
          changeSummary: 'Initial ingestion',
          createdAt: '2026-12-23T00:00:00Z',
        },
      ]),
      getDocumentChunks: vi.fn().mockResolvedValue([
        {
          id: 'chk-1',
          chunkIndex: 0,
          pageNumber: 1,
          startOffset: 0,
          endOffset: 50,
          tokenCount: 10,
          content: 'Zero-trust policy excerpt.',
        },
      ]),
      scanPii: vi.fn().mockResolvedValue({
        hadRedactions: true,
        totalRedactions: 1,
        findings: [{ category: 'EMAIL', count: 1 }],
        redactedPreview: 'Contact [REDACTED:EMAIL]',
      }),
      submitFeedback: vi.fn().mockResolvedValue(undefined),
      getRagQualityAnalytics: vi.fn().mockResolvedValue({
        tenantSlug: 'tenant-alpha',
        totalQueries: 0,
        totalFeedback: 0,
        positiveFeedback: 0,
        negativeFeedback: 0,
        satisfactionRatePercent: 0,
        averageGroundingScore: 0,
        averageTopRrfScore: 0,
        templateMetrics: [],
        documentMetrics: [],
        knowledgeGaps: [],
      }),
      listTemplates: vi.fn().mockResolvedValue([]),
      createTemplate: vi.fn(),
      deleteTemplate: vi.fn(),
      executeTemplate: vi.fn(),
    },
  };
});

const mockedApi = vi.mocked(docIntelApi);

describe('DocIntel Web App', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    mockedApi.listDocuments.mockResolvedValue([
      {
        id: 'doc-1',
        title: 'Security Runbook',
        contentType: 'text/markdown',
        tokenCount: 120,
        chunkCount: 2,
        createdAt: '2026-12-06T00:00:00Z',
      },
    ]);
    mockedApi.getUsage.mockResolvedValue({
      tenantSlug: 'tenant-alpha',
      tenantName: 'Alpha Engineering Labs',
      monthlyTokenQuota: 50000,
      monthlyTokensUsed: 120,
      remainingTokens: 49880,
      utilizationPercent: 0.24,
      quotaResetAt: '2027-01-01T00:00:00Z',
      documentCount: 1,
      totalQueries: 0,
      avgQueryLatencyMs: 0,
    });
    mockedApi.getAnalytics.mockResolvedValue({
      tenantSlug: 'tenant-alpha',
      p50LatencyMs: 6.2,
      p95LatencyMs: 12.8,
      cacheHitRatePercent: 50,
      dailySeries: [],
      topDocuments: [],
    });
  });

  it('loads tenant usage and documents on initial render', async () => {
    render(<App />);

    expect(await screen.findByText('Alpha Engineering Labs')).toBeInTheDocument();
    expect(screen.getByText('Security Runbook')).toBeInTheDocument();
    expect(mockedApi.listDocuments).toHaveBeenCalledWith('tenant-alpha', undefined);
  });

  it('switches tenant via X-Tenant-Id selector', async () => {
    render(<App />);
    await screen.findByText('Alpha Engineering Labs');

    mockedApi.getUsage.mockResolvedValueOnce({
      tenantSlug: 'tenant-beta',
      tenantName: 'Beta Financial Systems',
      monthlyTokenQuota: 25000,
      monthlyTokensUsed: 0,
      remainingTokens: 25000,
      utilizationPercent: 0,
      quotaResetAt: '2027-01-01T00:00:00Z',
      documentCount: 0,
      totalQueries: 0,
      avgQueryLatencyMs: 0,
    });
    mockedApi.listDocuments.mockResolvedValueOnce([]);

    fireEvent.change(screen.getByLabelText(/Active Tenant/i), {
      target: { value: 'tenant-beta' },
    });

    expect(await screen.findByText('Beta Financial Systems')).toBeInTheDocument();
    expect(mockedApi.listDocuments).toHaveBeenCalledWith('tenant-beta', undefined);
  });

  it('executes hybrid RAG query and opens clickable citation inspector', async () => {
    mockedApi.query.mockResolvedValueOnce({
      answer: 'Based on 1 retrieved source(s): [1] Zero-trust requires mTLS.',
      tokensConsumed: 24,
      latencyMs: 8.4,
      embeddingProvider: 'local-deterministic-hash-v1',
      queryLogId: 'qlog-123',
      citations: [
        {
          documentId: 'doc-1',
          title: 'Security Runbook',
          pageNumber: 2,
          chunkIndex: 1,
          snippet: 'Zero-trust requires mTLS across all internal microservices.',
          score: 0.032787,
          vectorScore: 0.812,
          bm25Score: 3.45,
        },
      ],
    });

    render(<App />);
    await screen.findByText('Alpha Engineering Labs');

    fireEvent.change(screen.getByLabelText('Search query'), {
      target: { value: 'What does zero-trust require?' },
    });
    fireEvent.click(screen.getByRole('button', { name: 'Run Query' }));

    const citationCard = await screen.findByRole('button', { name: /\[1\] Security Runbook/i });
    fireEvent.click(citationCard);

    expect(await screen.findByRole('region', { name: 'Selected Citation Inspector' })).toHaveTextContent(
      'Page 2, Chunk #1',
    );

    fireEvent.click(screen.getByRole('button', { name: 'Helpful' }));
    await waitFor(() => {
      expect(mockedApi.submitFeedback).toHaveBeenCalledWith(
        'tenant-alpha',
        { queryLogId: 'qlog-123', rating: 1 },
        undefined,
      );
      expect(screen.getByText(/Feedback recorded \(Helpful\)/i)).toBeInTheDocument();
    });
  });

  it('displays 429 quota exceeded alert when ingestion hits limit', async () => {
    mockedApi.ingestDocument.mockRejectedValueOnce(
      new ApiError(429, 'Monthly token quota exceeded', 'Tenant tenant-alpha exceeded monthly token quota.'),
    );

    render(<App />);
    await screen.findByText('Alpha Engineering Labs');

    fireEvent.change(screen.getByLabelText('Title'), { target: { value: 'Large Spec' } });
    fireEvent.change(screen.getByLabelText('Content'), { target: { value: 'Body content...' } });
    fireEvent.click(screen.getByRole('button', { name: 'Ingest & Index' }));

    await waitFor(() => {
      expect(screen.getByRole('alert')).toHaveTextContent('Quota Exceeded (429)');
    });
  });

  it('passes X-Api-Key when provided and surfaces 403 scope errors', async () => {
    mockedApi.ingestDocument.mockRejectedValueOnce(
      new ApiError(403, 'Insufficient API key scope', "This endpoint requires scope 'documents:write'."),
    );

    render(<App />);
    await screen.findByText('Alpha Engineering Labs');

    fireEvent.change(screen.getByLabelText(/API Key/i), {
      target: { value: 'di_alpha_read_dev_key_2026' },
    });

    await waitFor(() => {
      expect(mockedApi.listDocuments).toHaveBeenCalledWith('tenant-alpha', 'di_alpha_read_dev_key_2026');
    });

    fireEvent.change(screen.getByLabelText('Title'), { target: { value: 'Blocked Doc' } });
    fireEvent.change(screen.getByLabelText('Content'), { target: { value: 'Readonly key attempt' } });
    fireEvent.click(screen.getByRole('button', { name: 'Ingest & Index' }));

    await waitFor(() => {
      expect(screen.getByRole('alert')).toHaveTextContent('Access Denied (403)');
    });
  });

  it('supports async ingestion mode and surfaces 409 duplicate alerts', async () => {
    mockedApi.ingestDocument.mockRejectedValueOnce(
      new ApiError(409, 'Duplicate document content', 'Duplicate document content already exists.'),
    );

    render(<App />);
    await screen.findByText('Alpha Engineering Labs');
    expect(screen.getByText('Indexed')).toBeInTheDocument();

    fireEvent.click(screen.getByLabelText(/Enqueue asynchronously/i));
    fireEvent.change(screen.getByLabelText('Title'), { target: { value: 'Duplicate Spec' } });
    fireEvent.change(screen.getByLabelText('Content'), { target: { value: 'Same body' } });
    fireEvent.click(screen.getByRole('button', { name: 'Enqueue Async' }));

    await waitFor(() => {
      expect(mockedApi.ingestDocument).toHaveBeenCalledWith(
        'tenant-alpha',
        expect.objectContaining({ asyncMode: true }),
        undefined,
      );
      expect(screen.getByRole('alert')).toHaveTextContent('Duplicate Document (409)');
    });
  });

  it('opens document version/chunk inspector and runs PII dry-run scan in governance tab', async () => {
    render(<App />);
    await screen.findByText('Alpha Engineering Labs');

    fireEvent.click(screen.getByRole('button', { name: 'Inspect Security Runbook' }));
    const inspector = await screen.findByRole('region', { name: 'Document Version and Chunk Inspector' });
    expect(inspector).toHaveTextContent('v1 (2 chunks)');
    expect(inspector).toHaveTextContent('Zero-trust policy excerpt.');

    fireEvent.click(screen.getByRole('button', { name: 'Governance & Keys' }));
    const scanInput = await screen.findByLabelText('Sample Text');
    fireEvent.change(scanInput, { target: { value: 'Contact ops@example.org' } });
    fireEvent.click(screen.getByRole('button', { name: 'Run PII Dry-Run Scan' }));

    const scanResult = await screen.findByRole('region', { name: 'PII Scan Result' });
    expect(scanResult).toHaveTextContent('EMAIL: 1');
    expect(scanResult).toHaveTextContent('[REDACTED:EMAIL]');
  });
});
