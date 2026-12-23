import React, { useState } from 'react';
import type { DocumentChunkDetail, DocumentSummary, DocumentVersionSummary } from '../types/api';
import { FileDropZone } from './FileDropZone';

interface DocumentIngestPanelProps {
  documents: DocumentSummary[];
  submitting: boolean;
  onIngest: (payload: {
    title: string;
    content: string;
    contentType: string;
    tags?: string[];
    asyncMode?: boolean;
    redactPii?: boolean;
  }) => Promise<void>;
  onDelete: (id: string) => Promise<void>;
  onInspectDocument?: (id: string) => Promise<{
    versions: DocumentVersionSummary[];
    chunks: DocumentChunkDetail[];
  }>;
}

export const DocumentIngestPanel: React.FC<DocumentIngestPanelProps> = ({
  documents,
  submitting,
  onIngest,
  onDelete,
  onInspectDocument,
}) => {
  const [title, setTitle] = useState('');
  const [contentType, setContentType] = useState('text/markdown');
  const [content, setContent] = useState('');
  const [tagsInput, setTagsInput] = useState('');
  const [filterText, setFilterText] = useState('');
  const [asyncMode, setAsyncMode] = useState(false);
  const [redactPii, setRedactPii] = useState(false);
  const [inspectedDoc, setInspectedDoc] = useState<{
    title: string;
    versions: DocumentVersionSummary[];
    chunks: DocumentChunkDetail[];
  } | null>(null);

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!title.trim() || !content.trim()) return;
    const tags = tagsInput
      .split(',')
      .map((t) => t.trim())
      .filter(Boolean);

    await onIngest({
      title: title.trim(),
      content: content.trim(),
      contentType,
      tags: tags.length > 0 ? tags : undefined,
      asyncMode,
      redactPii,
    });
    setTitle('');
    setContent('');
    setTagsInput('');
  };

  const visibleDocuments = filterText.trim()
    ? documents.filter((doc) => {
        const q = filterText.trim().toLowerCase();
        return (
          doc.title.toLowerCase().includes(q) ||
          doc.contentType.toLowerCase().includes(q) ||
          (doc.tags ?? []).some((t) => t.toLowerCase().includes(q))
        );
      })
    : documents;

  return (
    <section className="card" aria-label="Document Ingestion">
      <h2>Ingest Document</h2>
      <FileDropZone
        disabled={submitting}
        onFileLoaded={(file) => {
          setTitle(file.title);
          setContent(file.content);
          setContentType(file.contentType);
        }}
      />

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
            <option value="text/csv">CSV Table (text/csv)</option>
            <option value="text/tab-separated-values">TSV Table (text/tab-separated-values)</option>
          </select>
        </div>

        <div className="field">
          <label htmlFor="doc-tags">Tags (comma-separated, optional)</label>
          <input
            id="doc-tags"
            type="text"
            placeholder="security, compliance, architecture"
            value={tagsInput}
            onChange={(e) => setTagsInput(e.target.value)}
          />
        </div>

        <div className="field">
          <label htmlFor="doc-content">Content</label>
          <textarea
            id="doc-content"
            rows={5}
            placeholder="Paste document text, Markdown, JSON, or CSV..."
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

        <label className="checkbox-row">
          <input
            type="checkbox"
            checked={redactPii}
            onChange={(e) => setRedactPii(e.target.checked)}
          />
          <span>Auto-redact PII &amp; secrets before indexing (Email, SSN, Luhn Card, JWT)</span>
        </label>

        <button type="submit" className="btn-primary" disabled={submitting}>
          {submitting ? 'Chunking & Indexing...' : asyncMode ? 'Enqueue Async' : 'Ingest & Index'}
        </button>
      </form>

      <div className="doc-list">
        <div className="card-header">
          <h3>Tenant Corpus ({visibleDocuments.length})</h3>
          {documents.length > 0 && (
            <input
              aria-label="Filter corpus"
              className="filter-input"
              type="search"
              placeholder="Filter by title or tag..."
              value={filterText}
              onChange={(e) => setFilterText(e.target.value)}
            />
          )}
        </div>
        {visibleDocuments.length === 0 ? (
          <p className="muted">No documents indexed in this tenant yet.</p>
        ) : (
          <ul>
            {visibleDocuments.map((doc) => {
              const status = doc.status ?? 'Indexed';
              return (
                <li key={doc.id} className="doc-item">
                  <div>
                    <div className="doc-title-row">
                      <strong>{doc.title}</strong>
                      <span className={`badge status-${status.toLowerCase()}`}>{status}</span>
                      {doc.version && doc.version > 1 && <span className="badge">v{doc.version}</span>}
                    </div>
                    <span className="meta">
                      {doc.contentType} · {doc.chunkCount} chunks · {doc.tokenCount} tokens
                    </span>
                  </div>
                  <div className="doc-title-row">
                    {onInspectDocument && (
                      <button
                        type="button"
                        className="btn-ghost"
                        style={{ color: 'var(--accent)' }}
                        onClick={async () => {
                          const data = await onInspectDocument(doc.id);
                          setInspectedDoc({ title: doc.title, ...data });
                        }}
                        aria-label={`Inspect ${doc.title}`}
                      >
                        Inspect
                      </button>
                    )}
                    <button
                      type="button"
                      className="btn-ghost"
                      onClick={() => onDelete(doc.id)}
                      aria-label={`Delete ${doc.title}`}
                    >
                      Delete
                    </button>
                  </div>
                </li>
              );
            })}
          </ul>
        )}

        {inspectedDoc && (
          <div className="citation-inspector" role="region" aria-label="Document Version and Chunk Inspector">
            <div className="card-header">
              <h4>Inspector — {inspectedDoc.title}</h4>
              <button type="button" className="btn-ghost" onClick={() => setInspectedDoc(null)}>
                Close
              </button>
            </div>
            <p className="meta">
              Versions ({inspectedDoc.versions.length}):{' '}
              {inspectedDoc.versions.map((v) => `v${v.versionNumber} (${v.chunkCount} chunks)`).join(' · ') || 'v1'}
            </p>
            <p className="meta">Indexed Chunks ({inspectedDoc.chunks.length}):</p>
            {inspectedDoc.chunks.slice(0, 4).map((c) => (
              <div key={c.id} className="meta" style={{ marginTop: '0.35rem' }}>
                <strong>#{c.chunkIndex} (p.{c.pageNumber}, {c.tokenCount} tok):</strong> {c.content.slice(0, 120)}
              </div>
            ))}
          </div>
        )}
      </div>
    </section>
  );
};
