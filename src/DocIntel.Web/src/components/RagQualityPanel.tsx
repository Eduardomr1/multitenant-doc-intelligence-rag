import React, { useEffect, useState } from 'react';
import type { RagQualityAnalytics } from '../types/api';

export interface RagQualityPanelProps {
  analytics: RagQualityAnalytics | null;
  loading?: boolean;
  fromDate: string;
  toDate: string;
  onDateRangeChange: (from: string, to: string) => void;
}

export const RagQualityPanel: React.FC<RagQualityPanelProps> = ({
  analytics,
  loading = false,
  fromDate,
  toDate,
  onDateRangeChange,
}) => {
  const [localFrom, setLocalFrom] = useState(fromDate);
  const [localTo, setLocalTo] = useState(toDate);

  useEffect(() => {
    setLocalFrom(fromDate);
    setLocalTo(toDate);
  }, [fromDate, toDate]);

  const handleApply = (e: React.FormEvent) => {
    e.preventDefault();
    onDateRangeChange(localFrom, localTo);
  };

  const handleClear = () => {
    setLocalFrom('');
    setLocalTo('');
    onDateRangeChange('', '');
  };

  return (
    <section className="card" aria-label="RAG Quality Analytics">
      <div className="card-header">
        <h2>RAG Quality &amp; Feedback Analytics</h2>
        {analytics && (
          <span className="badge">{analytics.totalQueries} queries analyzed</span>
        )}
      </div>

      <form
        onSubmit={handleApply}
        style={{
          display: 'flex',
          flexWrap: 'wrap',
          gap: '0.6rem',
          alignItems: 'flex-end',
          marginBottom: '1rem',
        }}
      >
        <label style={{ display: 'flex', flexDirection: 'column', gap: '0.25rem' }}>
          <span className="stat-label">From Date</span>
          <input
            aria-label="From Date"
            type="date"
            value={localFrom}
            onChange={(e) => setLocalFrom(e.target.value)}
          />
        </label>
        <label style={{ display: 'flex', flexDirection: 'column', gap: '0.25rem' }}>
          <span className="stat-label">To Date</span>
          <input
            aria-label="To Date"
            type="date"
            value={localTo}
            onChange={(e) => setLocalTo(e.target.value)}
          />
        </label>
        <button type="submit" className="btn-primary" disabled={loading}>
          Apply Filter
        </button>
        <button type="button" className="btn-secondary" onClick={handleClear} disabled={loading}>
          Clear
        </button>
      </form>

      {loading && !analytics ? (
        <p className="muted">Loading RAG quality analytics...</p>
      ) : !analytics ? (
        <p className="muted">No RAG quality telemetry available for this tenant.</p>
      ) : (
        <div className="stack">
          <div className="quota-stats" style={{ gridTemplateColumns: 'repeat(4, 1fr)' }}>
            <div>
              <span className="stat-label">Satisfaction Rate</span>
              <strong>{analytics.satisfactionRatePercent.toFixed(1)}%</strong>
            </div>
            <div>
              <span className="stat-label">Avg Grounding Score</span>
              <strong>{(analytics.averageGroundingScore * 100).toFixed(1)}%</strong>
            </div>
            <div>
              <span className="stat-label">Avg Hybrid RRF</span>
              <strong>{analytics.averageTopRrfScore.toFixed(4)}</strong>
            </div>
            <div>
              <span className="stat-label">Answer Feedback</span>
              <strong>
                +{analytics.positiveFeedback} / -{analytics.negativeFeedback}
              </strong>
            </div>
          </div>

          <div className="doc-list">
            <h3>Prompt Template Helpfulness</h3>
            {analytics.templateMetrics.length === 0 ? (
              <p className="muted">No prompt template executions recorded in this period.</p>
            ) : (
              <ul style={{ listStyle: 'none', padding: 0, margin: 0, display: 'grid', gap: '0.5rem' }}>
                {analytics.templateMetrics.map((tpl) => (
                  <li key={tpl.templateId} className="doc-item">
                    <div>
                      <strong>{tpl.templateName}</strong>
                      <div className="muted">
                        {tpl.executionCount} runs · Grounding {(tpl.averageGroundingScore * 100).toFixed(1)}%
                      </div>
                    </div>
                    <span className="badge">
                      {tpl.satisfactionRatePercent.toFixed(0)}% helpful (+{tpl.positiveFeedback}/-{tpl.negativeFeedback})
                    </span>
                  </li>
                ))}
              </ul>
            )}
          </div>

          <div className="doc-list">
            <h3>Document Source Helpfulness</h3>
            {analytics.documentMetrics.length === 0 ? (
              <p className="muted">No document feedback recorded in this period.</p>
            ) : (
              <ul style={{ listStyle: 'none', padding: 0, margin: 0, display: 'grid', gap: '0.5rem' }}>
                {analytics.documentMetrics.map((doc) => (
                  <li key={doc.documentId} className="doc-item">
                    <div>
                      <strong>{doc.title}</strong>
                      <div className="muted">{doc.citationCount} citations</div>
                    </div>
                    <span className="badge">
                      {doc.satisfactionRatePercent.toFixed(0)}% helpful (+{doc.positiveFeedback}/-{doc.negativeFeedback})
                    </span>
                  </li>
                ))}
              </ul>
            )}
          </div>

          <div className="doc-list">
            <h3>Detected Knowledge Gaps</h3>
            {analytics.knowledgeGaps.length === 0 ? (
              <p className="muted">No knowledge gaps detected in this period.</p>
            ) : (
              <ul style={{ listStyle: 'none', padding: 0, margin: 0, display: 'grid', gap: '0.5rem' }}>
                {analytics.knowledgeGaps.map((gap) => (
                  <li
                    key={`${gap.queryText}-${gap.lastAskedAt}`}
                    className="doc-item"
                    style={{ flexDirection: 'column', alignItems: 'stretch', gap: '0.3rem' }}
                  >
                    <div style={{ display: 'flex', justifyContent: 'space-between', gap: '0.5rem' }}>
                      <strong>{gap.queryText}</strong>
                      <span className="badge">
                        {gap.occurrenceCount}x · -{gap.negativeFeedbackCount} feedback
                      </span>
                    </div>
                    <div className="muted">
                      {gap.reason} · RRF {gap.averageTopRrfScore.toFixed(4)} · Grounding{' '}
                      {(gap.averageGroundingScore * 100).toFixed(0)}%
                    </div>
                  </li>
                ))}
              </ul>
            )}
          </div>
        </div>
      )}
    </section>
  );
};
