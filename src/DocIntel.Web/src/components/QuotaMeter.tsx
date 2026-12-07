import React from 'react';
import type { TenantUsage } from '../types/api';

interface QuotaMeterProps {
  usage: TenantUsage | null;
  loading: boolean;
}

export const QuotaMeter: React.FC<QuotaMeterProps> = ({ usage, loading }) => {
  if (loading && !usage) {
    return (
      <section className="card quota-card" aria-label="Tenant Quota">
        <h2>Tenant Quota &amp; Telemetry</h2>
        <p className="muted">Loading tenant usage...</p>
      </section>
    );
  }

  if (!usage) {
    return (
      <section className="card quota-card" aria-label="Tenant Quota">
        <h2>Tenant Quota &amp; Telemetry</h2>
        <p className="muted">Connect to API to view live quota metrics.</p>
      </section>
    );
  }

  const pct = Math.min(100, Math.max(0, usage.utilizationPercent));
  const barTone = pct >= 90 ? 'danger' : pct >= 70 ? 'warn' : 'ok';

  return (
    <section className="card quota-card" aria-label="Tenant Quota">
      <div className="card-header">
        <h2>{usage.tenantName}</h2>
        <span className="badge">{usage.tenantSlug}</span>
      </div>

      <div className="quota-bar-track" role="progressbar" aria-valuenow={pct} aria-valuemin={0} aria-valuemax={100}>
        <div className={`quota-bar-fill ${barTone}`} style={{ width: `${pct}%` }} />
      </div>

      <div className="quota-stats">
        <div>
          <span className="stat-label">Tokens Used</span>
          <strong>{usage.monthlyTokensUsed.toLocaleString()} / {usage.monthlyTokenQuota.toLocaleString()}</strong>
        </div>
        <div>
          <span className="stat-label">Remaining</span>
          <strong>{usage.remainingTokens.toLocaleString()}</strong>
        </div>
        <div>
          <span className="stat-label">Documents</span>
          <strong>{usage.documentCount}</strong>
        </div>
        <div>
          <span className="stat-label">Queries / Avg Latency</span>
          <strong>{usage.totalQueries} ({usage.avgQueryLatencyMs.toFixed(1)} ms)</strong>
        </div>
      </div>
    </section>
  );
};
