import React from 'react';

const PRESET_TENANTS = [
  { slug: 'tenant-alpha', label: 'Alpha Engineering Labs (50k quota)' },
  { slug: 'tenant-beta', label: 'Beta Financial Systems (25k quota)' },
  { slug: 'tenant-gamma', label: 'Gamma BioResearch (10k quota)' },
];

interface TenantSelectorProps {
  tenantId: string;
  onChange: (slug: string) => void;
}

export const TenantSelector: React.FC<TenantSelectorProps> = ({ tenantId, onChange }) => {
  return (
    <div className="tenant-selector">
      <label htmlFor="tenant-select">Active Tenant (X-Tenant-Id)</label>
      <select
        id="tenant-select"
        value={tenantId}
        onChange={(e) => onChange(e.target.value)}
      >
        {PRESET_TENANTS.map((t) => (
          <option key={t.slug} value={t.slug}>
            {t.label}
          </option>
        ))}
      </select>
    </div>
  );
};
