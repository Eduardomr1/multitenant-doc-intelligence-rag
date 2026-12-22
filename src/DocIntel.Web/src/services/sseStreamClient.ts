import type { Citation, ProblemDetailsError } from '../types/api';
import { ApiError } from './docIntelApi';

export interface SseDonePayload {
  tokensConsumed: number;
  latencyMs: number;
  embeddingProvider: string;
  synthesizerProvider: string;
}

export interface SseStreamCallbacks {
  onCitations?: (citations: Citation[]) => void;
  onDelta?: (delta: string) => void;
  onDone?: (payload: SseDonePayload) => void;
  onError?: (error: Error) => void;
}

export interface StreamRagQueryParams {
  baseUrl?: string;
  tenantId: string;
  apiKey?: string;
  query: string;
  topK: number;
  signal?: AbortSignal;
}

const DEFAULT_API_BASE = (import.meta.env.VITE_API_BASE_URL as string | undefined) ?? '';

function extractDeltaText(rawData: string): string {
  try {
    const parsed: unknown = JSON.parse(rawData);
    if (typeof parsed === 'string') {
      return parsed;
    }
    if (parsed !== null && typeof parsed === 'object') {
      const record = parsed as Record<string, unknown>;
      if (typeof record.text === 'string') return record.text;
      if (typeof record.delta === 'string') return record.delta;
      if (typeof record.token === 'string') return record.token;
      if (typeof record.content === 'string') return record.content;
    }
  } catch {
    // Plain-text SSE delta payload
  }
  return rawData;
}

function parseCitationsPayload(rawData: string): Citation[] {
  const parsed: unknown = JSON.parse(rawData);
  if (Array.isArray(parsed)) {
    return parsed as Citation[];
  }
  if (parsed !== null && typeof parsed === 'object') {
    const record = parsed as Record<string, unknown>;
    if (Array.isArray(record.citations)) {
      return record.citations as Citation[];
    }
  }
  return [];
}

function parseDonePayload(rawData: string): SseDonePayload {
  const parsed = JSON.parse(rawData) as Partial<SseDonePayload>;
  return {
    tokensConsumed: typeof parsed.tokensConsumed === 'number' ? parsed.tokensConsumed : 0,
    latencyMs: typeof parsed.latencyMs === 'number' ? parsed.latencyMs : 0,
    embeddingProvider: typeof parsed.embeddingProvider === 'string' ? parsed.embeddingProvider : '',
    synthesizerProvider:
      typeof parsed.synthesizerProvider === 'string' ? parsed.synthesizerProvider : '',
  };
}

function parseErrorPayload(rawData: string): Error {
  try {
    const parsed = JSON.parse(rawData) as Partial<ProblemDetailsError> & { message?: string };
    const detail = parsed.detail ?? parsed.message ?? parsed.title;
    if (detail) {
      return new Error(detail);
    }
  } catch {
    // Plain-text SSE error payload
  }
  return new Error(rawData || 'Streaming query failed.');
}

function dispatchSseFrame(rawFrame: string, callbacks: SseStreamCallbacks): void {
  const lines = rawFrame.split('\n');
  let eventType = 'message';
  const dataLines: string[] = [];

  for (const line of lines) {
    if (line.length === 0 || line.startsWith(':')) {
      continue;
    }

    const colonIndex = line.indexOf(':');
    const field = colonIndex === -1 ? line : line.slice(0, colonIndex);
    let value = colonIndex === -1 ? '' : line.slice(colonIndex + 1);
    if (value.startsWith(' ')) {
      value = value.slice(1);
    }

    if (field === 'event') {
      eventType = value.trim() || 'message';
    } else if (field === 'data') {
      dataLines.push(value);
    }
  }

  if (dataLines.length === 0) {
    return;
  }

  const data = dataLines.join('\n');

  switch (eventType) {
    case 'citations': {
      try {
        callbacks.onCitations?.(parseCitationsPayload(data));
      } catch (err) {
        callbacks.onError?.(
          err instanceof Error ? err : new Error('Failed to parse SSE citations payload.'),
        );
      }
      break;
    }
    case 'delta': {
      callbacks.onDelta?.(extractDeltaText(data));
      break;
    }
    case 'done': {
      try {
        callbacks.onDone?.(parseDonePayload(data));
      } catch (err) {
        callbacks.onError?.(
          err instanceof Error ? err : new Error('Failed to parse SSE done payload.'),
        );
      }
      break;
    }
    case 'error': {
      callbacks.onError?.(parseErrorPayload(data));
      break;
    }
    default:
      break;
  }
}

function consumeSseBuffer(
  buffer: string,
  callbacks: SseStreamCallbacks,
  flush: boolean,
): string {
  // Hold a trailing CR across chunk boundaries so CRLF pairs normalize cleanly.
  const holdTrailingCr = !flush && buffer.endsWith('\r');
  const working = holdTrailingCr ? buffer.slice(0, -1) : buffer;
  const normalized = working.replace(/\r\n/g, '\n').replace(/\r/g, '\n');

  let remaining = normalized;
  let boundaryIndex = remaining.indexOf('\n\n');

  while (boundaryIndex !== -1) {
    const frame = remaining.slice(0, boundaryIndex);
    remaining = remaining.slice(boundaryIndex + 2);
    if (frame.trim().length > 0) {
      dispatchSseFrame(frame, callbacks);
    }
    boundaryIndex = remaining.indexOf('\n\n');
  }

  if (flush && remaining.trim().length > 0) {
    dispatchSseFrame(remaining, callbacks);
    return '';
  }

  return holdTrailingCr ? `${remaining}\r` : remaining;
}

async function buildHttpError(response: Response): Promise<ApiError> {
  let title = `HTTP ${response.status}`;
  let detail = response.statusText || '';

  try {
    const rawBody = await response.text();
    if (rawBody.trim().length > 0) {
      const problem = JSON.parse(rawBody) as ProblemDetailsError;
      if (problem.title) {
        title = problem.title;
      }
      if (problem.detail) {
        detail = problem.detail;
      }
    }
  } catch {
    // Non-JSON error response body; fall back to HTTP status metadata.
  }

  const descriptiveDetail =
    detail ||
    (title && title !== `HTTP ${response.status}`
      ? `${title} (HTTP ${response.status})`
      : `HTTP ${response.status}`);

  return new ApiError(response.status, title, descriptiveDetail);
}

export async function streamRagQuery(
  params: StreamRagQueryParams,
  callbacks: SseStreamCallbacks,
): Promise<void> {
  const resolvedBase = (params.baseUrl ?? DEFAULT_API_BASE).replace(/\/+$/, '');
  const url = `${resolvedBase}/api/v1/query/stream`;

  const headers = new Headers({
    'Content-Type': 'application/json',
    Accept: 'text/event-stream',
  });

  const trimmedKey = params.apiKey?.trim();
  if (trimmedKey) {
    headers.set('X-Api-Key', trimmedKey);
  } else {
    headers.set('X-Tenant-Id', params.tenantId);
  }

  let response: Response;
  try {
    response = await fetch(url, {
      method: 'POST',
      headers,
      body: JSON.stringify({
        query: params.query,
        topK: params.topK,
      }),
      signal: params.signal,
    });
  } catch (err) {
    const error = err instanceof Error ? err : new Error(String(err));
    if (error.name !== 'AbortError') {
      callbacks.onError?.(error);
    }
    throw error;
  }

  if (!response.ok) {
    const apiError = await buildHttpError(response);
    callbacks.onError?.(apiError);
    throw apiError;
  }

  if (!response.body) {
    const bodyError = new Error('Streaming response body is unavailable.');
    callbacks.onError?.(bodyError);
    throw bodyError;
  }

  const reader = response.body.getReader();
  const decoder = new TextDecoder('utf-8');
  let buffer = '';

  try {
    while (true) {
      const { done, value } = await reader.read();
      if (done) {
        buffer += decoder.decode();
        break;
      }
      if (value) {
        buffer += decoder.decode(value, { stream: true });
        buffer = consumeSseBuffer(buffer, callbacks, false);
      }
    }

    if (buffer.trim().length > 0) {
      consumeSseBuffer(buffer, callbacks, true);
    }
  } catch (err) {
    const error = err instanceof Error ? err : new Error(String(err));
    if (error.name !== 'AbortError') {
      callbacks.onError?.(error);
    }
    throw error;
  } finally {
    reader.releaseLock();
  }
}
