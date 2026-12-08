import React from 'react';

const PRESET_TENANTS = [
  { slug: 'tenant-alpha', label: 'Alpha Engineering Labs (50k quota)' },
  { slug: 'tenant-beta', label: 'Beta Financial Systems (25k quota)' },
  { slug: 'tenant-gamma', label: 'Gamma BioResearch (10k quota)' },
];

interface TenantSelectorProps {
  tenantId: string;
  apiKey: string;
  onChange: (slug: string) => void;
  onApiKeyChange: (key: string) => void;
}

export const TenantSelector: React.FC<TenantSelectorProps> = ({
  tenantId,
  apiKey,
  onChange,
  onApiKeyChange,
}) => {
  const usingApiKey = apiKey.trim().length > 0;

  return (
    <div className="auth-controls">
      <div className="tenant-selector">
        <label htmlFor="tenant-select">Active Tenant (X-Tenant-Id)</label>
        <select
          id="tenant-select"
          value={tenantId}
          onChange={(e) => onChange(e.target.value)}
          disabled={usingApiKey}
        >
          {PRESET_TENANTS.map((t) => (
            <option key={t.slug} value={t.slug}>
              {t.label}
            </option>
          ))}
        </select>
      </div>

      <div className="tenant-selector">
        <label htmlFor="api-key-input">API Key (optional X-Api-Key)</label>
        <input
          id="api-key-input"
          type="password"
          placeholder="di_alpha_full_dev_key_2026"
          value={apiKey}
          onChange={(e) => onApiKeyChange(e.target.value)}
          autoComplete="off"
        />
      </div>
    </div>
  );
};
