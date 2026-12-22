import React, { useEffect, useId, useState } from 'react';

export const AVAILABLE_API_KEY_SCOPES = [
  'documents:read',
  'documents:write',
  'query:run',
  'admin:usage',
] as const;

export const AVAILABLE_WEBHOOK_EVENTS = [
  'document.ingested',
  'document.failed',
  'document.deleted',
  'quota.exceeded',
] as const;

export interface ApiKeySummary {
  id: string;
  label: string;
  keyPrefix?: string;
  scopes: string[];
  isActive: boolean;
  createdAt: string;
  expiresAt?: string | null;
  lastUsedAt?: string | null;
  revokedAt?: string | null;
}

export interface WebhookSummary {
  id: string;
  url: string;
  events: string[];
  isActive: boolean;
  createdAt: string;
  lastTriggeredAt?: string | null;
}

export interface GovernancePanelProps {
  apiKeys: ApiKeySummary[];
  webhooks: WebhookSummary[];
  newlyCreatedRawKey?: string | null;
  loading?: boolean;
  onDismissRawKey?: () => void;
  onCreateApiKey: (payload: { label: string; scopes: string[] }) => void | Promise<void>;
  onRotateApiKey: (keyId: string) => void | Promise<void>;
  onRevokeApiKey: (keyId: string) => void | Promise<void>;
  onCreateWebhook: (payload: { url: string; events: string[] }) => void | Promise<void>;
  onDeleteWebhook: (webhookId: string) => void | Promise<void>;
}

function formatDate(iso: string): string {
  const parsed = new Date(iso);
  if (Number.isNaN(parsed.getTime())) {
    return iso;
  }
  return parsed.toISOString().slice(0, 10);
}

export const GovernancePanel: React.FC<GovernancePanelProps> = ({
  apiKeys,
  webhooks,
  newlyCreatedRawKey = null,
  loading = false,
  onDismissRawKey,
  onCreateApiKey,
  onRotateApiKey,
  onRevokeApiKey,
  onCreateWebhook,
  onDeleteWebhook,
}) => {
  const baseId = useId();
  const headingId = `${baseId}-heading`;
  const keyLabelId = `${baseId}-key-label`;
  const webhookUrlId = `${baseId}-webhook-url`;

  const [keyLabel, setKeyLabel] = useState('');
  const [selectedScopes, setSelectedScopes] = useState<string[]>([]);
  const [scopeError, setScopeError] = useState<string | null>(null);
  const [creatingKey, setCreatingKey] = useState(false);
  const [copiedKey, setCopiedKey] = useState(false);

  const [webhookUrl, setWebhookUrl] = useState('');
  const [selectedEvents, setSelectedEvents] = useState<string[]>([]);
  const [eventError, setEventError] = useState<string | null>(null);
  const [creatingWebhook, setCreatingWebhook] = useState(false);

  useEffect(() => {
    setCopiedKey(false);
  }, [newlyCreatedRawKey]);

  const toggleScope = (scope: string) => {
    setScopeError(null);
    setSelectedScopes((prev) =>
      prev.includes(scope) ? prev.filter((item) => item !== scope) : [...prev, scope],
    );
  };

  const toggleEvent = (eventName: string) => {
    setEventError(null);
    setSelectedEvents((prev) =>
      prev.includes(eventName) ? prev.filter((item) => item !== eventName) : [...prev, eventName],
    );
  };

  const handleCreateApiKey = async (e: React.FormEvent<HTMLFormElement>) => {
    e.preventDefault();
    const trimmedLabel = keyLabel.trim();
    if (!trimmedLabel || creatingKey) return;

    if (selectedScopes.length === 0) {
      setScopeError('Select at least one API key scope.');
      return;
    }

    setScopeError(null);
    setCreatingKey(true);
    try {
      await onCreateApiKey({
        label: trimmedLabel,
        scopes: [...selectedScopes],
      });
      setKeyLabel('');
      setSelectedScopes([]);
    } finally {
      setCreatingKey(false);
    }
  };

  const handleCopyRawKey = async () => {
    if (!newlyCreatedRawKey) return;
    try {
      await navigator.clipboard?.writeText(newlyCreatedRawKey);
      setCopiedKey(true);
    } catch {
      setCopiedKey(false);
    }
  };

  const handleCreateWebhook = async (e: React.FormEvent<HTMLFormElement>) => {
    e.preventDefault();
    const trimmedUrl = webhookUrl.trim();
    if (!trimmedUrl || creatingWebhook) return;

    if (selectedEvents.length === 0) {
      setEventError('Select at least one webhook event.');
      return;
    }

    setEventError(null);
    setCreatingWebhook(true);
    try {
      await onCreateWebhook({
        url: trimmedUrl,
        events: [...selectedEvents],
      });
      setWebhookUrl('');
      setSelectedEvents([]);
    } finally {
      setCreatingWebhook(false);
    }
  };

  return (
    <section className="card governance-panel stack" aria-labelledby={headingId}>
      <div className="card-header" style={{ marginBottom: 0 }}>
        <h2 id={headingId}>Tenant Governance &amp; Security</h2>
        <span className="badge">
          {apiKeys.filter((k) => k.isActive).length} active keys · {webhooks.length} webhooks
        </span>
      </div>

      {/* API Key Lifecycle Section */}
      <div className="stack">
        <div className="card-header" style={{ marginBottom: 0 }}>
          <h3 style={{ margin: 0, fontSize: '0.98rem' }}>API Key Lifecycle</h3>
          <span className="meta">{apiKeys.length} total</span>
        </div>

        {newlyCreatedRawKey && (
          <div
            role="status"
            aria-live="polite"
            aria-label="One-time API key"
            style={{
              background: 'rgba(34, 197, 94, 0.12)',
              border: '1px solid var(--ok)',
              borderRadius: '10px',
              padding: '0.9rem 1rem',
              display: 'flex',
              flexDirection: 'column',
              gap: '0.55rem',
            }}
          >
            <strong style={{ color: 'var(--ok)', fontSize: '0.9rem' }}>
              Copy this API key now — it will only be shown once.
            </strong>
            <code
              data-testid="raw-api-key-value"
              style={{
                display: 'block',
                background: 'var(--bg)',
                border: '1px solid var(--border)',
                borderRadius: '6px',
                padding: '0.5rem 0.65rem',
                fontSize: '0.85rem',
                wordBreak: 'break-all',
                color: 'var(--text)',
              }}
            >
              {newlyCreatedRawKey}
            </code>
            <div style={{ display: 'flex', flexWrap: 'wrap', gap: '0.5rem', alignItems: 'center' }}>
              <button
                type="button"
                className="btn-primary"
                onClick={() => void handleCopyRawKey()}
              >
                {copiedKey ? 'Copied!' : 'Copy Key'}
              </button>
              {onDismissRawKey && (
                <button
                  type="button"
                  className="btn-ghost"
                  onClick={onDismissRawKey}
                  style={{ color: 'var(--muted)' }}
                >
                  Dismiss
                </button>
              )}
            </div>
          </div>
        )}

        <form onSubmit={handleCreateApiKey} className="stack" aria-label="Create scoped API key">
          <div className="field">
            <label htmlFor={keyLabelId}>API Key Label</label>
            <input
              id={keyLabelId}
              name="apiKeyLabel"
              type="text"
              placeholder="e.g. CI Ingest Service"
              value={keyLabel}
              onChange={(e) => setKeyLabel(e.target.value)}
              disabled={creatingKey || loading}
              autoComplete="off"
              spellCheck={false}
              required
            />
          </div>

          <fieldset
            style={{
              border: '1px solid var(--border)',
              borderRadius: '8px',
              padding: '0.7rem 0.85rem',
              margin: 0,
            }}
          >
            <legend style={{ fontSize: '0.82rem', color: 'var(--muted)', padding: '0 0.35rem' }}>
              Scopes
            </legend>
            <div style={{ display: 'flex', flexWrap: 'wrap', gap: '0.75rem' }}>
              {AVAILABLE_API_KEY_SCOPES.map((scope) => {
                const checkboxId = `${baseId}-scope-${scope.replace(':', '-')}`;
                return (
                  <div
                    key={scope}
                    style={{ display: 'flex', alignItems: 'center', gap: '0.4rem' }}
                  >
                    <input
                      id={checkboxId}
                      name="scopes"
                      type="checkbox"
                      value={scope}
                      checked={selectedScopes.includes(scope)}
                      onChange={() => toggleScope(scope)}
                      disabled={creatingKey || loading}
                    />
                    <label htmlFor={checkboxId} style={{ fontSize: '0.85rem', cursor: 'pointer' }}>
                      {scope}
                    </label>
                  </div>
                );
              })}
            </div>
            {scopeError && (
              <p
                role="alert"
                style={{ margin: '0.5rem 0 0', color: 'var(--danger)', fontSize: '0.82rem' }}
              >
                {scopeError}
              </p>
            )}
          </fieldset>

          <button type="submit" className="btn-primary" disabled={creatingKey || loading}>
            {creatingKey ? 'Creating Key...' : 'Create API Key'}
          </button>
        </form>

        <div className="doc-list" style={{ marginTop: '0.25rem' }}>
          {apiKeys.length === 0 ? (
            <p className="muted">No scoped API keys configured for this tenant yet.</p>
          ) : (
            <ul>
              {apiKeys.map((apiKey) => (
                <li key={apiKey.id} className="doc-item" style={{ alignItems: 'flex-start' }}>
                  <div style={{ display: 'flex', flexDirection: 'column', gap: '0.35rem', minWidth: 0 }}>
                    <div className="doc-title-row" style={{ flexWrap: 'wrap' }}>
                      <strong>{apiKey.label}</strong>
                      <span
                        className={`badge ${apiKey.isActive ? 'status-indexed' : 'status-failed'}`}
                      >
                        {apiKey.isActive ? 'Active' : 'Revoked'}
                      </span>
                      {apiKey.keyPrefix && <span className="meta">{apiKey.keyPrefix}…</span>}
                    </div>
                    <div style={{ display: 'flex', flexWrap: 'wrap', gap: '0.35rem' }}>
                      {apiKey.scopes.map((scope) => (
                        <span key={scope} className="badge">
                          {scope}
                        </span>
                      ))}
                    </div>
                    <span className="meta">
                      Created {formatDate(apiKey.createdAt)}
                      {apiKey.lastUsedAt ? ` · Last used ${formatDate(apiKey.lastUsedAt)}` : ''}
                      {apiKey.expiresAt ? ` · Expires ${formatDate(apiKey.expiresAt)}` : ''}
                    </span>
                  </div>

                  <div style={{ display: 'flex', gap: '0.4rem', flexShrink: 0 }}>
                    <button
                      type="button"
                      className="btn-ghost"
                      style={{ color: 'var(--accent)' }}
                      onClick={() => void onRotateApiKey(apiKey.id)}
                      disabled={!apiKey.isActive || loading}
                      aria-label={`Rotate ${apiKey.label}`}
                    >
                      Rotate
                    </button>
                    <button
                      type="button"
                      className="btn-ghost"
                      onClick={() => void onRevokeApiKey(apiKey.id)}
                      disabled={!apiKey.isActive || loading}
                      aria-label={`Revoke ${apiKey.label}`}
                    >
                      Revoke
                    </button>
                  </div>
                </li>
              ))}
            </ul>
          )}
        </div>
      </div>

      <hr style={{ border: 'none', borderTop: '1px solid var(--border)', margin: '0.25rem 0' }} />

      {/* Tenant Webhooks Section */}
      <div className="stack">
        <div className="card-header" style={{ marginBottom: 0 }}>
          <h3 style={{ margin: 0, fontSize: '0.98rem' }}>Tenant Webhooks</h3>
          <span className="meta">{webhooks.length} registered</span>
        </div>

        <form onSubmit={handleCreateWebhook} className="stack" aria-label="Register tenant webhook">
          <div className="field">
            <label htmlFor={webhookUrlId}>Webhook URL</label>
            <input
              id={webhookUrlId}
              name="webhookUrl"
              type="url"
              placeholder="https://hooks.example.com/docintel"
              value={webhookUrl}
              onChange={(e) => setWebhookUrl(e.target.value)}
              disabled={creatingWebhook || loading}
              autoComplete="off"
              autoCapitalize="none"
              spellCheck={false}
              required
            />
          </div>

          <fieldset
            style={{
              border: '1px solid var(--border)',
              borderRadius: '8px',
              padding: '0.7rem 0.85rem',
              margin: 0,
            }}
          >
            <legend style={{ fontSize: '0.82rem', color: 'var(--muted)', padding: '0 0.35rem' }}>
              Webhook Events
            </legend>
            <div style={{ display: 'flex', flexWrap: 'wrap', gap: '0.75rem' }}>
              {AVAILABLE_WEBHOOK_EVENTS.map((eventName) => {
                const checkboxId = `${baseId}-event-${eventName.replace(/\./g, '-')}`;
                return (
                  <div
                    key={eventName}
                    style={{ display: 'flex', alignItems: 'center', gap: '0.4rem' }}
                  >
                    <input
                      id={checkboxId}
                      name="webhookEvents"
                      type="checkbox"
                      value={eventName}
                      checked={selectedEvents.includes(eventName)}
                      onChange={() => toggleEvent(eventName)}
                      disabled={creatingWebhook || loading}
                    />
                    <label htmlFor={checkboxId} style={{ fontSize: '0.85rem', cursor: 'pointer' }}>
                      {eventName}
                    </label>
                  </div>
                );
              })}
            </div>
            {eventError && (
              <p
                role="alert"
                style={{ margin: '0.5rem 0 0', color: 'var(--danger)', fontSize: '0.82rem' }}
              >
                {eventError}
              </p>
            )}
          </fieldset>

          <button type="submit" className="btn-primary" disabled={creatingWebhook || loading}>
            {creatingWebhook ? 'Registering...' : 'Register Webhook'}
          </button>
        </form>

        <div className="doc-list" style={{ marginTop: '0.25rem' }}>
          {webhooks.length === 0 ? (
            <p className="muted">No webhooks registered for this tenant yet.</p>
          ) : (
            <ul>
              {webhooks.map((hook) => (
                <li key={hook.id} className="doc-item" style={{ alignItems: 'flex-start' }}>
                  <div style={{ display: 'flex', flexDirection: 'column', gap: '0.35rem', minWidth: 0 }}>
                    <div className="doc-title-row" style={{ flexWrap: 'wrap' }}>
                      <strong style={{ wordBreak: 'break-all' }}>{hook.url}</strong>
                      <span
                        className={`badge ${hook.isActive ? 'status-indexed' : 'status-failed'}`}
                      >
                        {hook.isActive ? 'Active' : 'Inactive'}
                      </span>
                    </div>
                    <div style={{ display: 'flex', flexWrap: 'wrap', gap: '0.35rem' }}>
                      {hook.events.map((eventName) => (
                        <span key={eventName} className="badge">
                          {eventName}
                        </span>
                      ))}
                    </div>
                    <span className="meta">
                      Registered {formatDate(hook.createdAt)}
                      {hook.lastTriggeredAt
                        ? ` · Last triggered ${formatDate(hook.lastTriggeredAt)}`
                        : ''}
                    </span>
                  </div>

                  <button
                    type="button"
                    className="btn-ghost"
                    onClick={() => void onDeleteWebhook(hook.id)}
                    disabled={loading}
                    aria-label={`Delete ${hook.url}`}
                  >
                    Delete
                  </button>
                </li>
              ))}
            </ul>
          )}
        </div>
      </div>
    </section>
  );
};
