import React, { useState } from 'react';
import type { PiiScanResponse } from '../types/api';

interface PiiScannerCardProps {
  onScan: (text: string) => Promise<PiiScanResponse>;
}

export const PiiScannerCard: React.FC<PiiScannerCardProps> = ({ onScan }) => {
  const [sampleText, setSampleText] = useState('');
  const [scanning, setScanning] = useState(false);
  const [result, setResult] = useState<PiiScanResponse | null>(null);
  const [error, setError] = useState<string | null>(null);

  const handleScan = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!sampleText.trim()) return;
    setScanning(true);
    setError(null);
    try {
      const scan = await onScan(sampleText);
      setResult(scan);
    } catch (err) {
      setError(err instanceof Error ? err.message : 'PII scan failed.');
    } finally {
      setScanning(false);
    }
  };

  return (
    <section className="card" aria-label="PII Dry-Run Scanner">
      <h2>PII &amp; Secret Dry-Run Scanner</h2>
      <p className="muted">
        Test Luhn-verified credit cards, SSNs, emails, phone numbers, IPv4 addresses, and JWT/API tokens before indexing.
      </p>
      <form onSubmit={handleScan} className="stack">
        <div className="field">
          <label htmlFor="pii-scan-input">Sample Text</label>
          <textarea
            id="pii-scan-input"
            rows={3}
            placeholder="Paste sample text containing emails, SSNs, or tokens..."
            value={sampleText}
            onChange={(e) => setSampleText(e.target.value)}
            required
          />
        </div>
        <button type="submit" className="btn-primary" disabled={scanning}>
          {scanning ? 'Scanning...' : 'Run PII Dry-Run Scan'}
        </button>
      </form>

      {error && (
        <p className="alert-banner" role="alert">
          {error}
        </p>
      )}

      {result && (
        <div className="citation-inspector" role="region" aria-label="PII Scan Result">
          <div className="doc-title-row">
            <strong>{result.hadRedactions ? `${result.totalRedactions} redaction(s) detected` : 'No PII detected'}</strong>
            {result.findings.map((f) => (
              <span key={f.category} className="badge">
                {f.category}: {f.count}
              </span>
            ))}
          </div>
          <p className="meta">Sanitized Preview:</p>
          <p>{result.redactedPreview}</p>
        </div>
      )}
    </section>
  );
};
