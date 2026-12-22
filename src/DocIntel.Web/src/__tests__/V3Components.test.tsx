import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ChatSessionsPanel } from '../components/ChatSessionsPanel';
import type { ChatSessionDetail, ChatSessionSummary } from '../components/ChatSessionsPanel';
import { GovernancePanel } from '../components/GovernancePanel';
import type { ApiKeySummary, WebhookSummary } from '../components/GovernancePanel';
import { ApiError } from '../services/docIntelApi';
import { streamRagQuery } from '../services/sseStreamClient';
import type { SseDonePayload } from '../services/sseStreamClient';
import type { Citation } from '../types/api';

function createChunkedStream(chunks: string[]): ReadableStream<Uint8Array> {
  const encoder = new TextEncoder();
  return new ReadableStream<Uint8Array>({
    start(controller) {
      for (const chunk of chunks) {
        controller.enqueue(encoder.encode(chunk));
      }
      controller.close();
    },
  });
}

afterEach(() => {
  vi.restoreAllMocks();
});

describe('sseStreamClient', () => {
  it('parses split SSE frames (citations, multiple delta, done) cleanly across chunk boundaries', async () => {
    const sampleCitations: Citation[] = [
      {
        documentId: 'doc-1',
        title: 'Zero-Trust Spec',
        pageNumber: 3,
        chunkIndex: 2,
        snippet: 'All service-to-service traffic must enforce mutual TLS.',
        score: 0.0321,
        vectorScore: 0.884,
        bm25Score: 4.12,
      },
    ];
    const donePayload: SseDonePayload = {
      tokensConsumed: 148,
      latencyMs: 42.7,
      embeddingProvider: 'local-deterministic-hash-v1',
      synthesizerProvider: 'extractive-grounded-v1',
    };

    const fullWirePayload =
      `event: citations\r\ndata: ${JSON.stringify(sampleCitations)}\r\n\r\n` +
      `event: delta\r\ndata: ${JSON.stringify({ text: 'Zero-trust ' })}\r\n\r\n` +
      `event: delta\r\ndata: ${JSON.stringify({ delta: 'enforces mTLS ' })}\r\n\r\n` +
      `event: delta\n` +
      `data: across microservices.\n\n` +
      `event: done\r\ndata: ${JSON.stringify(donePayload)}\r\n\r\n`;

    // Deliberately slice mid-header, mid-JSON, and mid-CRLF boundary
    const splitChunks = [
      fullWirePayload.slice(0, 27),
      fullWirePayload.slice(27, 89),
      fullWirePayload.slice(89, 185),
      fullWirePayload.slice(185, 250),
      fullWirePayload.slice(250, 310),
      fullWirePayload.slice(310),
    ];

    const fetchSpy = vi.spyOn(globalThis, 'fetch').mockResolvedValueOnce({
      ok: true,
      status: 200,
      statusText: 'OK',
      body: createChunkedStream(splitChunks),
    } as unknown as Response);

    const onCitations = vi.fn();
    const deltas: string[] = [];
    const onDelta = vi.fn((chunk: string) => {
      deltas.push(chunk);
    });
    const onDone = vi.fn();
    const onError = vi.fn();

    await streamRagQuery(
      {
        baseUrl: 'http://localhost:5000/',
        tenantId: 'tenant-alpha',
        apiKey: 'di_alpha_secret_key',
        query: 'What does zero-trust enforce?',
        topK: 5,
      },
      { onCitations, onDelta, onDone, onError },
    );

    expect(fetchSpy).toHaveBeenCalledTimes(1);
    const [requestUrl, requestInit] = fetchSpy.mock.calls[0];
    expect(requestUrl).toBe('http://localhost:5000/api/v1/query/stream');
    expect(requestInit?.method).toBe('POST');
    const sentHeaders = new Headers(requestInit?.headers);
    expect(sentHeaders.get('X-Api-Key')).toBe('di_alpha_secret_key');
    expect(sentHeaders.get('X-Tenant-Id')).toBeNull();
    expect(sentHeaders.get('Accept')).toBe('text/event-stream');
    expect(requestInit?.body).toBe(
      JSON.stringify({ query: 'What does zero-trust enforce?', topK: 5 }),
    );

    expect(onCitations).toHaveBeenCalledTimes(1);
    expect(onCitations).toHaveBeenCalledWith(sampleCitations);
    expect(onDelta).toHaveBeenCalledTimes(3);
    expect(deltas.join('')).toBe('Zero-trust enforces mTLS across microservices.');
    expect(onDone).toHaveBeenCalledTimes(1);
    expect(onDone).toHaveBeenCalledWith(donePayload);
    expect(onError).not.toHaveBeenCalled();
  });

  it('throws descriptive RFC 7807 error and invokes onError on HTTP 429 quota exceeded', async () => {
    const problemJson = JSON.stringify({
      status: 429,
      title: 'Monthly token quota exceeded',
      detail: 'Tenant tenant-alpha exceeded its monthly token quota.',
    });

    const fetchSpy = vi.spyOn(globalThis, 'fetch').mockResolvedValueOnce({
      ok: false,
      status: 429,
      statusText: 'Too Many Requests',
      text: vi.fn().mockResolvedValueOnce(problemJson),
    } as unknown as Response);

    const onError = vi.fn();

    let caughtError: unknown;
    try {
      await streamRagQuery(
        {
          tenantId: 'tenant-alpha',
          query: 'Summarize compliance report',
          topK: 3,
        },
        { onError },
      );
    } catch (err) {
      caughtError = err;
    }

    const [, requestInit] = fetchSpy.mock.calls[0];
    const sentHeaders = new Headers(requestInit?.headers);
    expect(sentHeaders.get('X-Tenant-Id')).toBe('tenant-alpha');
    expect(sentHeaders.get('X-Api-Key')).toBeNull();

    expect(caughtError).toBeInstanceOf(ApiError);
    const apiErr = caughtError as ApiError;
    expect(apiErr.status).toBe(429);
    expect(apiErr.detail).toContain('Tenant tenant-alpha exceeded its monthly token quota.');
    expect(apiErr.message).toContain('Tenant tenant-alpha exceeded its monthly token quota.');
    expect(onError).toHaveBeenCalledWith(apiErr);
  });

  it('invokes onError when receiving an SSE error event frame', async () => {
    vi.spyOn(globalThis, 'fetch').mockResolvedValueOnce({
      ok: true,
      status: 200,
      statusText: 'OK',
      body: createChunkedStream([
        'event: error\ndata: {"detail":"Synthesizer timed out"}\n\n',
      ]),
    } as unknown as Response);

    const onError = vi.fn();

    await streamRagQuery(
      { tenantId: 'tenant-alpha', query: 'Trigger stream error', topK: 3 },
      { onError },
    );

    expect(onError).toHaveBeenCalledTimes(1);
    expect(onError.mock.calls[0][0]).toBeInstanceOf(Error);
    expect((onError.mock.calls[0][0] as Error).message).toBe('Synthesizer timed out');
  });
});

describe('ChatSessionsPanel', () => {
  const sampleSessions: ChatSessionSummary[] = [
    {
      id: 'sess-1',
      title: 'Zero-Trust Audit',
      createdAt: '2026-12-20T10:00:00Z',
      updatedAt: '2026-12-20T10:15:00Z',
      messageCount: 2,
    },
    {
      id: 'sess-2',
      title: 'SOC2 Evidence Check',
      createdAt: '2026-12-21T09:00:00Z',
      updatedAt: '2026-12-21T09:05:00Z',
      messageCount: 0,
    },
  ];

  const sampleActiveSession: ChatSessionDetail = {
    id: 'sess-1',
    title: 'Zero-Trust Audit',
    createdAt: '2026-12-20T10:00:00Z',
    updatedAt: '2026-12-20T10:15:00Z',
    messageCount: 2,
    messages: [
      {
        id: 'msg-1',
        role: 'user',
        content: 'How is mTLS enforced between services?',
        createdAt: '2026-12-20T10:10:00Z',
      },
      {
        id: 'msg-2',
        role: 'assistant',
        content: 'All east-west traffic requires mTLS certificates rotated every 24 hours.',
        tokensConsumed: 64,
        createdAt: '2026-12-20T10:11:00Z',
        citations: [
          {
            documentId: 'doc-10',
            title: 'Security Runbook',
            pageNumber: 4,
            chunkIndex: 1,
            snippet: 'Service mesh sidecars enforce strict mTLS with 24h certificate rotation.',
            score: 0.0412,
            vectorScore: 0.912,
            bm25Score: 5.01,
          },
        ],
      },
    ],
  };

  it('creates a new session, selects a session, and deletes a session', async () => {
    const onCreateSession = vi.fn().mockResolvedValue(undefined);
    const onSelectSession = vi.fn();
    const onDeleteSession = vi.fn();
    const onSendMessage = vi.fn();

    render(
      <ChatSessionsPanel
        sessions={sampleSessions}
        activeSession={null}
        onCreateSession={onCreateSession}
        onSelectSession={onSelectSession}
        onDeleteSession={onDeleteSession}
        onSendMessage={onSendMessage}
      />,
    );

    const titleInput = screen.getByLabelText('New Session Title') as HTMLInputElement;
    fireEvent.change(titleInput, { target: { value: '  Incident Response Q&A  ' } });
    fireEvent.click(screen.getByRole('button', { name: 'New Session' }));

    await waitFor(() => {
      expect(onCreateSession).toHaveBeenCalledWith('Incident Response Q&A');
    });
    expect(titleInput.value).toBe('');

    fireEvent.click(screen.getByRole('button', { name: /^SOC2 Evidence Check/i }));
    expect(onSelectSession).toHaveBeenCalledWith('sess-2');

    fireEvent.click(screen.getByRole('button', { name: 'Delete Zero-Trust Audit' }));
    expect(onDeleteSession).toHaveBeenCalledWith('sess-1');
  });

  it('renders user and assistant bubbles with inline citations and sends messages', async () => {
    const onSendMessage = vi.fn().mockResolvedValue(undefined);

    render(
      <ChatSessionsPanel
        sessions={sampleSessions}
        activeSession={sampleActiveSession}
        onCreateSession={vi.fn()}
        onSelectSession={vi.fn()}
        onDeleteSession={vi.fn()}
        onSendMessage={onSendMessage}
      />,
    );

    expect(screen.getByText('How is mTLS enforced between services?')).toBeInTheDocument();
    expect(
      screen.getByText('All east-west traffic requires mTLS certificates rotated every 24 hours.'),
    ).toBeInTheDocument();

    const citationBadge = screen.getByRole('button', { name: /\[1\] Security Runbook p\.4/i });
    expect(citationBadge).toHaveAttribute('aria-expanded', 'false');
    fireEvent.click(citationBadge);
    expect(citationBadge).toHaveAttribute('aria-expanded', 'true');
    expect(
      screen.getByText(
        'Service mesh sidecars enforce strict mTLS with 24h certificate rotation.',
      ),
    ).toBeInTheDocument();

    const messageInput = screen.getByLabelText('Message') as HTMLInputElement;
    fireEvent.change(messageInput, { target: { value: 'What happens on cert expiry?' } });
    fireEvent.click(screen.getByRole('button', { name: 'Send' }));

    await waitFor(() => {
      expect(onSendMessage).toHaveBeenCalledWith('sess-1', 'What happens on cert expiry?', 5);
    });
    expect(messageInput.value).toBe('');
  });
});

describe('GovernancePanel', () => {
  const sampleApiKeys: ApiKeySummary[] = [
    {
      id: 'key-1',
      label: 'Ingest Worker Key',
      keyPrefix: 'di_alpha_91ab',
      scopes: ['documents:read', 'documents:write'],
      isActive: true,
      createdAt: '2026-12-10T12:00:00Z',
    },
    {
      id: 'key-2',
      label: 'Legacy Readonly Key',
      keyPrefix: 'di_alpha_00cd',
      scopes: ['documents:read'],
      isActive: false,
      createdAt: '2026-11-01T08:00:00Z',
      revokedAt: '2026-12-01T08:00:00Z',
    },
  ];

  const sampleWebhooks: WebhookSummary[] = [
    {
      id: 'wh-1',
      url: 'https://hooks.alpha.example/rag-events',
      events: ['document.ingested', 'quota.exceeded'],
      isActive: true,
      createdAt: '2026-12-15T14:00:00Z',
    },
  ];

  it('creates a scoped API key with selected scopes and validates empty scope selection', async () => {
    const onCreateApiKey = vi.fn().mockResolvedValue(undefined);

    render(
      <GovernancePanel
        apiKeys={sampleApiKeys}
        webhooks={sampleWebhooks}
        onCreateApiKey={onCreateApiKey}
        onRotateApiKey={vi.fn()}
        onRevokeApiKey={vi.fn()}
        onCreateWebhook={vi.fn()}
        onDeleteWebhook={vi.fn()}
      />,
    );

    const labelInput = screen.getByLabelText('API Key Label') as HTMLInputElement;
    fireEvent.change(labelInput, { target: { value: 'Analytics Runner' } });

    // Submitting without any scope selected shows validation error
    fireEvent.click(screen.getByRole('button', { name: 'Create API Key' }));
    expect(screen.getByRole('alert')).toHaveTextContent('Select at least one API key scope.');
    expect(onCreateApiKey).not.toHaveBeenCalled();

    fireEvent.click(screen.getByLabelText('documents:read'));
    fireEvent.click(screen.getByLabelText('query:run'));
    fireEvent.click(screen.getByLabelText('admin:usage'));
    fireEvent.click(screen.getByRole('button', { name: 'Create API Key' }));

    await waitFor(() => {
      expect(onCreateApiKey).toHaveBeenCalledWith({
        label: 'Analytics Runner',
        scopes: ['documents:read', 'query:run', 'admin:usage'],
      });
    });
    expect(labelInput.value).toBe('');
  });

  it('displays the copy-once raw API key banner and supports copying and dismissing', async () => {
    const writeText = vi.fn().mockResolvedValue(undefined);
    Object.defineProperty(navigator, 'clipboard', {
      configurable: true,
      value: { writeText },
    });
    const onDismissRawKey = vi.fn();

    render(
      <GovernancePanel
        apiKeys={sampleApiKeys}
        webhooks={sampleWebhooks}
        newlyCreatedRawKey="di_alpha_live_once_only_token_999"
        onDismissRawKey={onDismissRawKey}
        onCreateApiKey={vi.fn()}
        onRotateApiKey={vi.fn()}
        onRevokeApiKey={vi.fn()}
        onCreateWebhook={vi.fn()}
        onDeleteWebhook={vi.fn()}
      />,
    );

    expect(
      screen.getByText(/Copy this API key now — it will only be shown once/i),
    ).toBeInTheDocument();
    expect(screen.getByTestId('raw-api-key-value')).toHaveTextContent(
      'di_alpha_live_once_only_token_999',
    );

    fireEvent.click(screen.getByRole('button', { name: 'Copy Key' }));
    await waitFor(() => {
      expect(writeText).toHaveBeenCalledWith('di_alpha_live_once_only_token_999');
      expect(screen.getByRole('button', { name: 'Copied!' })).toBeInTheDocument();
    });

    fireEvent.click(screen.getByRole('button', { name: 'Dismiss' }));
    expect(onDismissRawKey).toHaveBeenCalledTimes(1);
  });

  it('rotates and revokes active keys and disables actions for revoked keys', () => {
    const onRotateApiKey = vi.fn();
    const onRevokeApiKey = vi.fn();

    render(
      <GovernancePanel
        apiKeys={sampleApiKeys}
        webhooks={sampleWebhooks}
        onCreateApiKey={vi.fn()}
        onRotateApiKey={onRotateApiKey}
        onRevokeApiKey={onRevokeApiKey}
        onCreateWebhook={vi.fn()}
        onDeleteWebhook={vi.fn()}
      />,
    );

    fireEvent.click(screen.getByRole('button', { name: 'Rotate Ingest Worker Key' }));
    expect(onRotateApiKey).toHaveBeenCalledWith('key-1');

    fireEvent.click(screen.getByRole('button', { name: 'Revoke Ingest Worker Key' }));
    expect(onRevokeApiKey).toHaveBeenCalledWith('key-1');

    expect(screen.getByRole('button', { name: 'Rotate Legacy Readonly Key' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Revoke Legacy Readonly Key' })).toBeDisabled();
  });

  it('registers a webhook with URL and events and deletes existing webhooks', async () => {
    const onCreateWebhook = vi.fn().mockResolvedValue(undefined);
    const onDeleteWebhook = vi.fn();

    render(
      <GovernancePanel
        apiKeys={sampleApiKeys}
        webhooks={sampleWebhooks}
        onCreateApiKey={vi.fn()}
        onRotateApiKey={vi.fn()}
        onRevokeApiKey={vi.fn()}
        onCreateWebhook={onCreateWebhook}
        onDeleteWebhook={onDeleteWebhook}
      />,
    );

    const urlInput = screen.getByLabelText('Webhook URL') as HTMLInputElement;
    fireEvent.change(urlInput, { target: { value: 'https://ops.alpha.example/hooks/docintel' } });
    fireEvent.click(screen.getByLabelText('document.ingested'));
    fireEvent.click(screen.getByLabelText('document.failed'));
    fireEvent.click(screen.getByRole('button', { name: 'Register Webhook' }));

    await waitFor(() => {
      expect(onCreateWebhook).toHaveBeenCalledWith({
        url: 'https://ops.alpha.example/hooks/docintel',
        events: ['document.ingested', 'document.failed'],
      });
    });
    expect(urlInput.value).toBe('');

    expect(screen.getByText('https://hooks.alpha.example/rag-events')).toBeInTheDocument();
    fireEvent.click(
      screen.getByRole('button', { name: 'Delete https://hooks.alpha.example/rag-events' }),
    );
    expect(onDeleteWebhook).toHaveBeenCalledWith('wh-1');
  });
});
