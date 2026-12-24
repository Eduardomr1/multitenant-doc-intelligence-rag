import React, { useState } from 'react';
import type { Citation, QueryResponse } from '../types/api';
import { CitationHighlighter } from './CitationHighlighter';

interface QueryConsoleProps {
  searching: boolean;
  streaming?: boolean;
  result: QueryResponse | null;
  onQuery: (payload: { query: string; topK: number; useStream: boolean }) => Promise<void>;
  onCancelStream?: () => void;
  onSubmitFeedback?: (queryLogId: string, rating: 1 | -1) => Promise<void>;
}

export const QueryConsole: React.FC<QueryConsoleProps> = ({
  searching,
  streaming = false,
  result,
  onQuery,
  onCancelStream,
  onSubmitFeedback,
}) => {
  const [queryText, setQueryText] = useState('');
  const [lastExecutedQuery, setLastExecutedQuery] = useState('');
  const [topK, setTopK] = useState(5);
  const [useStream, setUseStream] = useState(false);
  const [selectedCitation, setSelectedCitation] = useState<Citation | null>(null);
  const [feedbackSent, setFeedbackSent] = useState<1 | -1 | null>(null);

  const handleSearch = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!queryText.trim()) return;
    setSelectedCitation(null);
    setFeedbackSent(null);
    setLastExecutedQuery(queryText.trim());
    await onQuery({ query: queryText.trim(), topK, useStream });
  };

  return (
    <section className="card" aria-label="Hybrid RAG Query Console">
      <h2>Hybrid RAG Query Console (BM25 + Vector RRF + Reranker)</h2>
      <form onSubmit={handleSearch} className="query-form">
        <input
          aria-label="Search query"
          type="text"
          placeholder="Ask a question across the active tenant's documents..."
          value={queryText}
          onChange={(e) => setQueryText(e.target.value)}
          required
        />
        <select
          aria-label="Top K results"
          value={topK}
          onChange={(e) => setTopK(Number(e.target.value))}
        >
          <option value={3}>Top 3</option>
          <option value={5}>Top 5</option>
          <option value={10}>Top 10</option>
        </select>
        <button type="submit" className="btn-primary" disabled={searching}>
          {searching ? (streaming ? 'Streaming...' : 'Searching...') : 'Run Query'}
        </button>
        {streaming && onCancelStream && (
          <button type="button" className="btn-ghost" onClick={onCancelStream}>
            Cancel
          </button>
        )}
      </form>

      <label className="checkbox-row" style={{ marginBottom: '0.85rem' }}>
        <input
          type="checkbox"
          checked={useStream}
          onChange={(e) => setUseStream(e.target.checked)}
        />
        <span>Live SSE Streaming (/api/v1/query/stream)</span>
      </label>

      {result && (
        <div className="query-result">
          <div className="answer-box">
            <div className="answer-meta">
              <div className="doc-title-row">
                <span className="badge">{result.embeddingProvider}</span>
                {typeof result.groundingScore === 'number' && (
                  <span className="badge">Grounding: {Math.round(result.groundingScore * 100)}%</span>
                )}
              </div>
              <span className="meta">
                {result.latencyMs.toFixed(1)} ms · {result.tokensConsumed} tokens
              </span>
            </div>
            {result.expandedTerms && result.expandedTerms.length > 0 && (
              <p className="meta">Expanded query terms: {result.expandedTerms.join(', ')}</p>
            )}
            <p className="answer-text">{result.answer}</p>
            {result.queryLogId && onSubmitFeedback && (
              <div className="doc-title-row" style={{ marginTop: '0.65rem' }}>
                {feedbackSent ? (
                  <span className="meta">
                    Feedback recorded ({feedbackSent === 1 ? 'Helpful' : 'Needs improvement'}).
                  </span>
                ) : (
                  <>
                    <span className="meta">Rate answer quality:</span>
                    <button
                      type="button"
                      className="btn-ghost"
                      style={{ color: 'var(--ok)' }}
                      onClick={async () => {
                        await onSubmitFeedback(result.queryLogId!, 1);
                        setFeedbackSent(1);
                      }}
                    >
                      Helpful
                    </button>
                    <button
                      type="button"
                      className="btn-ghost"
                      onClick={async () => {
                        await onSubmitFeedback(result.queryLogId!, -1);
                        setFeedbackSent(-1);
                      }}
                    >
                      Not Helpful
                    </button>
                  </>
                )}
              </div>
            )}
          </div>

          <h3>Verifiable Citations ({result.citations.length})</h3>
          <div className="citations-grid">
            {result.citations.map((c, idx) => {
              const isSelected =
                selectedCitation?.documentId === c.documentId &&
                selectedCitation?.chunkIndex === c.chunkIndex;

              return (
                <button
                  type="button"
                  key={`${c.documentId}-${c.chunkIndex}`}
                  className={`citation-card ${isSelected ? 'selected' : ''}`}
                  onClick={() => setSelectedCitation(c)}
                >
                  <div className="citation-header">
                    <span className="citation-rank">[{idx + 1}] {c.title}</span>
                    <span className="badge">p.{c.pageNumber}</span>
                  </div>
                  <p className="citation-snippet">
                    <CitationHighlighter text={c.snippet} query={lastExecutedQuery} />
                  </p>
                  <div className="citation-scores">
                    <span>RRF: {c.score.toFixed(4)}</span>
                    <span>Vec: {c.vectorScore.toFixed(3)}</span>
                    <span>BM25: {c.bm25Score.toFixed(3)}</span>
                  </div>
                </button>
              );
            })}
          </div>

          {selectedCitation && (
            <div className="citation-inspector" role="region" aria-label="Selected Citation Inspector">
              <h4>
                Citation Detail — {selectedCitation.title} (Page {selectedCitation.pageNumber}, Chunk #{selectedCitation.chunkIndex})
              </h4>
              <p>
                <CitationHighlighter text={selectedCitation.snippet} query={lastExecutedQuery} />
              </p>
              <span className="meta">Document ID: {selectedCitation.documentId}</span>
            </div>
          )}
        </div>
      )}
    </section>
  );
};
