import React, { useState } from 'react';
import type { DocumentSummary } from '../types/api';

interface DocumentIngestPanelProps {
  documents: DocumentSummary[];
  submitting: boolean;
  onIngest: (payload: {
    title: string;
    content: string;
    contentType: string;
    asyncMode?: boolean;
  }) => Promise<void>;
  onDelete: (id: string) => Promise<void>;
}

export const DocumentIngestPanel: React.FC<DocumentIngestPanelProps> = ({
  documents,
  submitting,
  onIngest,
  onDelete,
}) => {
  const [title, setTitle] = useState('');
  const [contentType, setContentType] = useState('text/markdown');
  const [content, setContent] = useState('');
  const [asyncMode, setAsyncMode] = useState(false);

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!title.trim() || !content.trim()) return;
    await onIngest({
      title: title.trim(),
      content: content.trim(),
      contentType,
      asyncMode,
    });
    setTitle('');
    setContent('');
  };

  return (
    <section className="card" aria-label="Document Ingestion">
      <h2>Ingest Document</h2>
      <form onSubmit={handleSubmit} className="stack">
        <div className="field">
          <label htmlFor="doc-title">Title</label>
          <input
            id="doc-title"
            type="text"
            placeholder="e.g. Zero-Trust Architecture Spec"
            value={title}
            onChange={(e) => setTitle(e.target.value)}
            required
          />
        </div>

        <div className="field">
          <label htmlFor="doc-type">Format</label>
          <select
            id="doc-type"
            value={contentType}
            onChange={(e) => setContentType(e.target.value)}
          >
            <option value="text/markdown">Markdown (text/markdown)</option>
            <option value="text/plain">Plain Text (text/plain)</option>
            <option value="application/json">Structured JSON (application/json)</option>
          </select>
        </div>

        <div className="field">
          <label htmlFor="doc-content">Content</label>
          <textarea
            id="doc-content"
            rows={5}
            placeholder="Paste document text, Markdown, or JSON..."
            value={content}
            onChange={(e) => setContent(e.target.value)}
            required
          />
        </div>

        <label className="checkbox-row">
          <input
            type="checkbox"
            checked={asyncMode}
            onChange={(e) => setAsyncMode(e.target.checked)}
          />
          <span>Enqueue asynchronously via background worker (HTTP 202)</span>
        </label>

        <button type="submit" className="btn-primary" disabled={submitting}>
          {submitting ? 'Chunking & Indexing...' : asyncMode ? 'Enqueue Async' : 'Ingest & Index'}
        </button>
      </form>

      <div className="doc-list">
        <h3>Tenant Corpus ({documents.length})</h3>
        {documents.length === 0 ? (
          <p className="muted">No documents indexed in this tenant yet.</p>
        ) : (
          <ul>
            {documents.map((doc) => {
              const status = doc.status ?? 'Indexed';
              return (
                <li key={doc.id} className="doc-item">
                  <div>
                    <div className="doc-title-row">
                      <strong>{doc.title}</strong>
                      <span className={`badge status-${status.toLowerCase()}`}>{status}</span>
                    </div>
                    <span className="meta">
                      {doc.contentType} · {doc.chunkCount} chunks · {doc.tokenCount} tokens
                    </span>
                  </div>
                  <button
                    type="button"
                    className="btn-ghost"
                    onClick={() => onDelete(doc.id)}
                    aria-label={`Delete ${doc.title}`}
                  >
                    Delete
                  </button>
                </li>
              );
            })}
          </ul>
        )}
      </div>
    </section>
  );
};
