import React, { useState } from 'react';
import type { PromptTemplate, QueryResponse } from '../types/api';

export interface PromptTemplatesPanelProps {
  templates: PromptTemplate[];
  loading?: boolean;
  executingId?: string | null;
  lastResult?: QueryResponse | null;
  onCreateTemplate: (payload: {
    name: string;
    templateText: string;
    description?: string;
    defaultTopK?: number;
  }) => Promise<void> | void;
  onDeleteTemplate: (templateId: string) => Promise<void> | void;
  onExecuteTemplate: (
    templateId: string,
    variables: Record<string, string>,
  ) => Promise<void> | void;
}

export const PromptTemplatesPanel: React.FC<PromptTemplatesPanelProps> = ({
  templates,
  loading = false,
  executingId = null,
  lastResult = null,
  onCreateTemplate,
  onDeleteTemplate,
  onExecuteTemplate,
}) => {
  const [name, setName] = useState('');
  const [description, setDescription] = useState('');
  const [templateText, setTemplateText] = useState('');
  const [defaultTopK, setDefaultTopK] = useState(5);
  const [formError, setFormError] = useState<string | null>(null);
  const [varValues, setVarValues] = useState<Record<string, Record<string, string>>>({});

  const handleCreate = async (e: React.FormEvent) => {
    e.preventDefault();
    const trimmedName = name.trim();
    const trimmedText = templateText.trim();
    if (!trimmedName || !trimmedText) {
      setFormError('Template name and template text are required.');
      return;
    }
    setFormError(null);
    await onCreateTemplate({
      name: trimmedName,
      templateText: trimmedText,
      description: description.trim() || undefined,
      defaultTopK,
    });
    setName('');
    setDescription('');
    setTemplateText('');
    setDefaultTopK(5);
  };

  const handleVariableChange = (templateId: string, varName: string, value: string) => {
    setVarValues((prev) => ({
      ...prev,
      [templateId]: {
        ...(prev[templateId] ?? {}),
        [varName]: value,
      },
    }));
  };

  return (
    <section className="card" aria-label="Prompt Templates">
      <div className="card-header">
        <h2>Prompt Templates</h2>
        <span className="badge">{templates.length} saved</span>
      </div>

      <form onSubmit={handleCreate} className="stack" style={{ marginBottom: '1rem' }}>
        <div className="form-row">
          <label>
            Template Name
            <input
              aria-label="Template Name"
              type="text"
              placeholder="e.g. sla-check"
              value={name}
              onChange={(e) => setName(e.target.value)}
            />
          </label>
          <label>
            Default Top-K
            <input
              aria-label="Default Top-K"
              type="number"
              min={1}
              max={20}
              value={defaultTopK}
              onChange={(e) => setDefaultTopK(Number(e.target.value) || 5)}
            />
          </label>
        </div>

        <label>
          Description
          <input
            aria-label="Description"
            type="text"
            placeholder="Optional summary of when to use this template"
            value={description}
            onChange={(e) => setDescription(e.target.value)}
          />
        </label>

        <label>
          Template Text
          <textarea
            aria-label="Template Text"
            rows={2}
            placeholder="What is the uptime SLA for {{service}}?"
            value={templateText}
            onChange={(e) => setTemplateText(e.target.value)}
          />
        </label>

        {formError && (
          <div className="alert-banner" role="alert">
            {formError}
          </div>
        )}

        <div>
          <button type="submit" className="btn-primary" disabled={loading}>
            Create Template
          </button>
        </div>
      </form>

      {templates.length === 0 ? (
        <p className="muted">No prompt templates configured for this tenant yet.</p>
      ) : (
        <ul style={{ listStyle: 'none', padding: 0, margin: 0, display: 'grid', gap: '0.75rem' }}>
          {templates.map((tpl) => {
            const currentVars = varValues[tpl.id] ?? {};
            return (
              <li
                key={tpl.id}
                className="doc-item"
                style={{ flexDirection: 'column', alignItems: 'stretch', gap: '0.5rem' }}
              >
                <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: '0.5rem' }}>
                  <div>
                    <strong>{tpl.name}</strong>
                    {tpl.description && <div className="muted">{tpl.description}</div>}
                  </div>
                  <div style={{ display: 'flex', gap: '0.4rem' }}>
                    <button
                      type="button"
                      className="btn-primary"
                      aria-label={`Run ${tpl.name}`}
                      disabled={executingId === tpl.id}
                      onClick={() => void onExecuteTemplate(tpl.id, currentVars)}
                    >
                      {executingId === tpl.id ? 'Running...' : 'Run Template'}
                    </button>
                    <button
                      type="button"
                      className="btn-danger"
                      aria-label={`Delete ${tpl.name}`}
                      onClick={() => void onDeleteTemplate(tpl.id)}
                    >
                      Delete
                    </button>
                  </div>
                </div>

                <code style={{ fontSize: '0.85rem' }}>{tpl.templateText}</code>

                {tpl.variables.length > 0 && (
                  <div style={{ display: 'flex', flexWrap: 'wrap', gap: '0.5rem' }}>
                    {tpl.variables.map((v) => (
                      <label key={v} style={{ display: 'flex', flexDirection: 'column', gap: '0.2rem' }}>
                        <span className="stat-label">{`{{${v}}}`}</span>
                        <input
                          aria-label={`Variable ${v} for ${tpl.name}`}
                          type="text"
                          placeholder={`Enter ${v}`}
                          value={currentVars[v] ?? ''}
                          onChange={(e) => handleVariableChange(tpl.id, v, e.target.value)}
                        />
                      </label>
                    ))}
                  </div>
                )}
              </li>
            );
          })}
        </ul>
      )}

      {lastResult && (
        <div
          className="citation-inspector"
          role="region"
          aria-label="Template Execution Result"
          style={{ marginTop: '1rem' }}
        >
          <strong>Latest Template Answer</strong>
          <p>{lastResult.answer}</p>
          <span className="muted">
            {lastResult.citations.length} citations · Grounding{' '}
            {((lastResult.groundingScore ?? 1) * 100).toFixed(0)}% · {lastResult.latencyMs} ms
          </span>
        </div>
      )}
    </section>
  );
};
