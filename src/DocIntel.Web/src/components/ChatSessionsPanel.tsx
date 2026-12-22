import React, { useId, useState } from 'react';
import type { Citation } from '../types/api';

export interface ChatSessionSummary {
  id: string;
  title: string;
  createdAt: string;
  updatedAt: string;
  messageCount?: number;
}

export interface ChatMessageItem {
  id: string;
  role: 'user' | 'assistant' | string;
  content: string;
  citations?: Citation[];
  tokensConsumed?: number;
  createdAt: string;
}

export interface ChatSessionDetail extends ChatSessionSummary {
  messages: ChatMessageItem[];
}

export interface ChatSessionsPanelProps {
  sessions: ChatSessionSummary[];
  activeSession: ChatSessionDetail | null;
  loading?: boolean;
  sending?: boolean;
  onSelectSession: (sessionId: string) => void | Promise<void>;
  onCreateSession: (title: string) => void | Promise<void>;
  onDeleteSession: (sessionId: string) => void | Promise<void>;
  onSendMessage: (sessionId: string, content: string, topK: number) => void | Promise<void>;
}

function formatTimestamp(iso: string): string {
  const parsed = new Date(iso);
  if (Number.isNaN(parsed.getTime())) {
    return iso;
  }
  return parsed.toISOString().slice(0, 16).replace('T', ' ');
}

export const ChatSessionsPanel: React.FC<ChatSessionsPanelProps> = ({
  sessions,
  activeSession,
  loading = false,
  sending = false,
  onSelectSession,
  onCreateSession,
  onDeleteSession,
  onSendMessage,
}) => {
  const headingId = useId();
  const newSessionTitleId = useId();
  const messageInputId = useId();
  const topKSelectId = useId();

  const [newTitle, setNewTitle] = useState('');
  const [creating, setCreating] = useState(false);
  const [messageText, setMessageText] = useState('');
  const [topK, setTopK] = useState(5);
  const [expandedCitationKey, setExpandedCitationKey] = useState<string | null>(null);

  const handleCreateSession = async (e: React.FormEvent<HTMLFormElement>) => {
    e.preventDefault();
    const trimmed = newTitle.trim();
    if (!trimmed || creating) return;
    setCreating(true);
    try {
      await onCreateSession(trimmed);
      setNewTitle('');
    } finally {
      setCreating(false);
    }
  };

  const handleSendMessage = async (e: React.FormEvent<HTMLFormElement>) => {
    e.preventDefault();
    if (!activeSession || sending) return;
    const trimmed = messageText.trim();
    if (!trimmed) return;
    await onSendMessage(activeSession.id, trimmed, topK);
    setMessageText('');
  };

  const toggleCitation = (citationKey: string) => {
    setExpandedCitationKey((current) => (current === citationKey ? null : citationKey));
  };

  return (
    <section className="card chat-sessions-panel" aria-labelledby={headingId}>
      <div className="card-header">
        <h2 id={headingId}>Conversational RAG Sessions</h2>
        <span className="badge">
          {sessions.length} {sessions.length === 1 ? 'session' : 'sessions'}
        </span>
      </div>

      <div
        style={{
          display: 'grid',
          gridTemplateColumns: 'minmax(220px, 280px) minmax(0, 1fr)',
          gap: '1rem',
          alignItems: 'start',
        }}
      >
        <aside aria-label="Chat sessions" className="stack">
          <form onSubmit={handleCreateSession} className="stack" aria-label="New chat session">
            <div className="field">
              <label htmlFor={newSessionTitleId}>New Session Title</label>
              <input
                id={newSessionTitleId}
                name="sessionTitle"
                type="text"
                placeholder="e.g. Zero-Trust Policy Review"
                value={newTitle}
                onChange={(e) => setNewTitle(e.target.value)}
                disabled={creating || loading}
                required
              />
            </div>
            <button
              type="submit"
              className="btn-primary"
              disabled={creating || loading}
            >
              {creating ? 'Creating...' : 'New Session'}
            </button>
          </form>

          <div className="doc-list" style={{ marginTop: '0.25rem' }}>
            <h3>Sessions</h3>
            {sessions.length === 0 ? (
              <p className="muted">No chat sessions yet. Create one to start a conversation.</p>
            ) : (
              <ul>
                {sessions.map((session) => {
                  const isActive = activeSession?.id === session.id;
                  return (
                    <li
                      key={session.id}
                      className="doc-item"
                      style={{
                        borderColor: isActive ? 'var(--accent)' : undefined,
                        background: isActive ? 'rgba(79, 140, 255, 0.12)' : undefined,
                      }}
                    >
                      <button
                        type="button"
                        onClick={() => void onSelectSession(session.id)}
                        aria-current={isActive ? 'true' : undefined}
                        style={{
                          flex: 1,
                          textAlign: 'left',
                          background: 'transparent',
                          border: 'none',
                          color: 'inherit',
                          padding: 0,
                          cursor: 'pointer',
                          minWidth: 0,
                        }}
                      >
                        <strong
                          style={{
                            overflow: 'hidden',
                            textOverflow: 'ellipsis',
                            whiteSpace: 'nowrap',
                          }}
                        >
                          {session.title}
                        </strong>
                        <span className="meta">
                          {typeof session.messageCount === 'number'
                            ? `${session.messageCount} ${session.messageCount === 1 ? 'msg' : 'msgs'} · `
                            : ''}
                          {formatTimestamp(session.updatedAt)}
                        </span>
                      </button>
                      <button
                        type="button"
                        className="btn-ghost"
                        onClick={() => void onDeleteSession(session.id)}
                        disabled={loading}
                        aria-label={`Delete ${session.title}`}
                      >
                        Delete
                      </button>
                    </li>
                  );
                })}
              </ul>
            )}
          </div>
        </aside>

        <div className="stack" style={{ minWidth: 0 }}>
          {!activeSession ? (
            <div
              style={{
                background: 'var(--surface-alt)',
                border: '1px solid var(--border)',
                borderRadius: '10px',
                padding: '1.25rem',
              }}
            >
              <p className="muted" style={{ margin: 0 }}>
                Select an existing session or create a new one to begin a grounded multi-turn
                conversation.
              </p>
            </div>
          ) : (
            <>
              <div className="card-header" style={{ marginBottom: 0 }}>
                <h3 style={{ margin: 0, fontSize: '1rem' }}>{activeSession.title}</h3>
                <span className="meta">
                  {activeSession.messages.length}{' '}
                  {activeSession.messages.length === 1 ? 'message' : 'messages'}
                </span>
              </div>

              <div
                role="log"
                aria-live="polite"
                aria-label={`Conversation for ${activeSession.title}`}
                style={{
                  display: 'flex',
                  flexDirection: 'column',
                  gap: '0.75rem',
                  minHeight: '200px',
                  maxHeight: '420px',
                  overflowY: 'auto',
                  padding: '0.85rem',
                  borderRadius: '10px',
                  background: 'rgba(11, 16, 32, 0.55)',
                  border: '1px solid var(--border)',
                }}
              >
                {activeSession.messages.length === 0 ? (
                  <p className="muted" style={{ margin: 0 }}>
                    No messages yet. Ask a question across your tenant documents below.
                  </p>
                ) : (
                  activeSession.messages.map((msg) => {
                    const isUser = msg.role.toLowerCase() === 'user';
                    const citations = msg.citations ?? [];

                    return (
                      <article
                        key={msg.id}
                        data-role={isUser ? 'user' : 'assistant'}
                        style={{
                          alignSelf: isUser ? 'flex-end' : 'flex-start',
                          maxWidth: '88%',
                          background: isUser
                            ? 'rgba(79, 140, 255, 0.16)'
                            : 'var(--surface-alt)',
                          border: `1px solid ${isUser ? 'var(--accent)' : 'var(--border)'}`,
                          borderRadius: '10px',
                          padding: '0.75rem 0.9rem',
                        }}
                      >
                        <div
                          style={{
                            display: 'flex',
                            justifyContent: 'space-between',
                            alignItems: 'center',
                            gap: '0.75rem',
                            marginBottom: '0.35rem',
                          }}
                        >
                          <span className="badge">{isUser ? 'User' : 'Assistant'}</span>
                          <span className="meta">
                            {typeof msg.tokensConsumed === 'number'
                              ? `${msg.tokensConsumed} tokens · `
                              : ''}
                            {formatTimestamp(msg.createdAt)}
                          </span>
                        </div>

                        <p style={{ margin: 0, whiteSpace: 'pre-wrap' }}>{msg.content}</p>

                        {!isUser && citations.length > 0 && (
                          <div
                            style={{
                              display: 'flex',
                              flexDirection: 'column',
                              gap: '0.45rem',
                              marginTop: '0.6rem',
                            }}
                          >
                            <div
                              style={{
                                display: 'flex',
                                flexWrap: 'wrap',
                                gap: '0.35rem',
                              }}
                              aria-label="Message citations"
                            >
                              {citations.map((citation, idx) => {
                                const citationKey = `${msg.id}-${citation.documentId}-${citation.chunkIndex}-${idx}`;
                                const isExpanded = expandedCitationKey === citationKey;
                                return (
                                  <button
                                    key={citationKey}
                                    type="button"
                                    className="badge"
                                    aria-expanded={isExpanded}
                                    onClick={() => toggleCitation(citationKey)}
                                    style={{
                                      cursor: 'pointer',
                                      borderColor: isExpanded ? 'var(--accent)' : undefined,
                                    }}
                                  >
                                    [{idx + 1}] {citation.title} p.{citation.pageNumber}
                                  </button>
                                );
                              })}
                            </div>

                            {citations.map((citation, idx) => {
                              const citationKey = `${msg.id}-${citation.documentId}-${citation.chunkIndex}-${idx}`;
                              if (expandedCitationKey !== citationKey) {
                                return null;
                              }
                              return (
                                <div
                                  key={`${citationKey}-detail`}
                                  className="citation-inspector"
                                  style={{ marginTop: 0 }}
                                >
                                  <h4>
                                    [{idx + 1}] {citation.title} (Page {citation.pageNumber}, Chunk #
                                    {citation.chunkIndex})
                                  </h4>
                                  <p style={{ margin: '0 0 0.35rem', fontSize: '0.85rem' }}>
                                    {citation.snippet}
                                  </p>
                                  <span className="meta">
                                    RRF {citation.score.toFixed(4)} · Vec{' '}
                                    {citation.vectorScore.toFixed(3)} · BM25{' '}
                                    {citation.bm25Score.toFixed(3)}
                                  </span>
                                </div>
                              );
                            })}
                          </div>
                        )}
                      </article>
                    );
                  })
                )}
              </div>

              <form onSubmit={handleSendMessage} className="stack" aria-label="Send chat message">
                <div className="field">
                  <label htmlFor={messageInputId}>Message</label>
                  <div className="query-form" style={{ marginBottom: 0 }}>
                    <input
                      id={messageInputId}
                      name="chatMessage"
                      type="text"
                      placeholder="Ask a follow-up question..."
                      value={messageText}
                      onChange={(e) => setMessageText(e.target.value)}
                      disabled={sending || loading}
                      enterKeyHint="send"
                      required
                    />
                    <select
                      id={topKSelectId}
                      aria-label="Top K citations"
                      value={topK}
                      onChange={(e) => setTopK(Number(e.target.value))}
                      disabled={sending || loading}
                    >
                      <option value={3}>Top 3</option>
                      <option value={5}>Top 5</option>
                      <option value={10}>Top 10</option>
                    </select>
                    <button
                      type="submit"
                      className="btn-primary"
                      disabled={sending || loading}
                    >
                      {sending ? 'Sending...' : 'Send'}
                    </button>
                  </div>
                </div>
              </form>
            </>
          )}
        </div>
      </div>
    </section>
  );
};
