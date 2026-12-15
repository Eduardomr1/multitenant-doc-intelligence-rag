import React from 'react';

export interface DailyAnalyticsPoint {
  date: string;
  queryCount: number;
  tokensConsumed: number;
  avgLatencyMs: number;
}

export interface TopDocumentCitation {
  documentId: string;
  title: string;
  citationCount: number;
}

export interface AnalyticsPanelProps {
  dailySeries: DailyAnalyticsPoint[];
  topDocuments: TopDocumentCitation[];
  cacheHitRatePercent?: number;
}

const CHART_WIDTH = 480;
const CHART_HEIGHT = 176;
const PAD_LEFT = 36;
const PAD_RIGHT = 12;
const PAD_TOP = 18;
const PAD_BOTTOM = 28;

function formatShortDate(isoDate: string): string {
  return isoDate.length >= 10 ? isoDate.slice(5, 10) : isoDate;
}

function formatCompactCount(value: number): string {
  if (value >= 1_000_000) return `${(value / 1_000_000).toFixed(1)}M`;
  if (value >= 1_000) return `${(value / 1_000).toFixed(1)}k`;
  return String(value);
}

export const AnalyticsPanel: React.FC<AnalyticsPanelProps> = ({
  dailySeries,
  topDocuments,
  cacheHitRatePercent,
}) => {
  const totalTokens = dailySeries.reduce((sum, point) => sum + point.tokensConsumed, 0);
  const totalQueries = dailySeries.reduce((sum, point) => sum + point.queryCount, 0);
  const weightedLatencySum = dailySeries.reduce(
    (sum, point) => sum + point.avgLatencyMs * Math.max(point.queryCount, 1),
    0,
  );
  const latencyWeightTotal = dailySeries.reduce(
    (sum, point) => sum + Math.max(point.queryCount, 1),
    0,
  );
  const overallAvgLatencyMs = latencyWeightTotal > 0 ? weightedLatencySum / latencyWeightTotal : 0;

  const plotWidth = CHART_WIDTH - PAD_LEFT - PAD_RIGHT;
  const plotHeight = CHART_HEIGHT - PAD_TOP - PAD_BOTTOM;
  const maxTokens = Math.max(...dailySeries.map((d) => d.tokensConsumed), 1);
  const maxCitations = Math.max(...topDocuments.map((d) => d.citationCount), 1);

  const clampedCacheHit =
    typeof cacheHitRatePercent === 'number'
      ? Math.min(100, Math.max(0, cacheHitRatePercent))
      : undefined;

  return (
    <section className="card analytics-panel" aria-label="Tenant Analytics">
      <div className="card-header">
        <h2>Usage Analytics</h2>
        {clampedCacheHit !== undefined && (
          <span
            className="badge cache-hit-pill"
            aria-label={`Cache hit rate ${clampedCacheHit.toFixed(1)}%`}
            style={{
              color: clampedCacheHit >= 50 ? 'var(--ok, #22c55e)' : 'var(--warn, #f59e0b)',
            }}
          >
            Cache Hit: {clampedCacheHit.toFixed(1)}%
          </span>
        )}
      </div>

      {dailySeries.length === 0 ? (
        <p className="muted">No daily usage telemetry recorded yet.</p>
      ) : (
        <div>
          <div
            className="quota-stats"
            style={{ gridTemplateColumns: 'repeat(3, 1fr)', marginBottom: '0.85rem' }}
          >
            <div>
              <span className="stat-label">Period Tokens</span>
              <strong>{totalTokens.toLocaleString()}</strong>
            </div>
            <div>
              <span className="stat-label">Period Queries</span>
              <strong>{totalQueries.toLocaleString()}</strong>
            </div>
            <div>
              <span className="stat-label">Avg Latency</span>
              <strong>{overallAvgLatencyMs.toFixed(1)} ms</strong>
            </div>
          </div>

          <svg
            viewBox={`0 0 ${CHART_WIDTH} ${CHART_HEIGHT}`}
            width="100%"
            height={CHART_HEIGHT}
            role="img"
            aria-label="Daily token usage bar chart"
            style={{ display: 'block', overflow: 'visible' }}
          >
            <title>Daily token usage</title>

            {/* Reference gridlines */}
            <line
              x1={PAD_LEFT}
              y1={PAD_TOP}
              x2={CHART_WIDTH - PAD_RIGHT}
              y2={PAD_TOP}
              stroke="var(--border, #2a3558)"
              strokeDasharray="3 3"
              strokeWidth={1}
            />
            <line
              x1={PAD_LEFT}
              y1={PAD_TOP + plotHeight / 2}
              x2={CHART_WIDTH - PAD_RIGHT}
              y2={PAD_TOP + plotHeight / 2}
              stroke="var(--border, #2a3558)"
              strokeDasharray="3 3"
              strokeWidth={1}
            />
            <line
              x1={PAD_LEFT}
              y1={PAD_TOP + plotHeight}
              x2={CHART_WIDTH - PAD_RIGHT}
              y2={PAD_TOP + plotHeight}
              stroke="var(--border, #2a3558)"
              strokeWidth={1}
            />

            {/* Y-axis scale labels */}
            <text
              x={PAD_LEFT - 6}
              y={PAD_TOP + 4}
              textAnchor="end"
              fontSize={10}
              fill="var(--muted, #9aa7c7)"
            >
              {formatCompactCount(maxTokens)}
            </text>
            <text
              x={PAD_LEFT - 6}
              y={PAD_TOP + plotHeight + 3}
              textAnchor="end"
              fontSize={10}
              fill="var(--muted, #9aa7c7)"
            >
              0
            </text>

            {/* Daily bars */}
            {dailySeries.map((point, index) => {
              const slotWidth = plotWidth / dailySeries.length;
              const barWidth = Math.min(44, Math.max(8, slotWidth * 0.62));
              const x = PAD_LEFT + index * slotWidth + (slotWidth - barWidth) / 2;
              const ratio = Math.max(0, point.tokensConsumed) / maxTokens;
              const barHeight =
                point.tokensConsumed > 0 ? Math.max(2, ratio * plotHeight) : 0;
              const y = PAD_TOP + plotHeight - barHeight;

              return (
                <g key={point.date}>
                  <rect
                    className="analytics-bar"
                    x={x}
                    y={y}
                    width={barWidth}
                    height={barHeight}
                    rx={3}
                    fill="var(--accent, #4f8cff)"
                    data-date={point.date}
                    data-tokens={point.tokensConsumed}
                  >
                    <title>
                      {`${point.date}: ${point.tokensConsumed.toLocaleString()} tokens · ${point.queryCount} queries · ${point.avgLatencyMs.toFixed(1)} ms avg`}
                    </title>
                  </rect>
                  <text
                    x={x + barWidth / 2}
                    y={CHART_HEIGHT - 8}
                    textAnchor="middle"
                    fontSize={10}
                    fill="var(--muted, #9aa7c7)"
                  >
                    {formatShortDate(point.date)}
                  </text>
                </g>
              );
            })}
          </svg>
        </div>
      )}

      <div className="doc-list" style={{ marginTop: '1rem' }}>
        <h3>Top Cited Documents</h3>
        {topDocuments.length === 0 ? (
          <p className="muted">No document citations recorded yet.</p>
        ) : (
          <ol
            style={{
              listStyle: 'none',
              padding: 0,
              margin: 0,
              display: 'flex',
              flexDirection: 'column',
              gap: '0.5rem',
            }}
          >
            {topDocuments.map((doc) => {
              const widthPct = Math.min(100, Math.max(0, (doc.citationCount / maxCitations) * 100));
              return (
                <li
                  key={doc.documentId}
                  className="doc-item"
                  style={{ flexDirection: 'column', alignItems: 'stretch', gap: '0.35rem' }}
                >
                  <div
                    style={{
                      display: 'flex',
                      justifyContent: 'space-between',
                      alignItems: 'center',
                      gap: '0.5rem',
                    }}
                  >
                    <strong>{doc.title}</strong>
                    <span className="badge">
                      {doc.citationCount} {doc.citationCount === 1 ? 'citation' : 'citations'}
                    </span>
                  </div>
                  <div className="quota-bar-track" style={{ height: '6px', marginBottom: 0 }}>
                    <div
                      className="quota-bar-fill ok"
                      style={{ width: `${widthPct}%`, background: 'var(--accent, #4f8cff)' }}
                    />
                  </div>
                </li>
              );
            })}
          </ol>
        )}
      </div>
    </section>
  );
};
