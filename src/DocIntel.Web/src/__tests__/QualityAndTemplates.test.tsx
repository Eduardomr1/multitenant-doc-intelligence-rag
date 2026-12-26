import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import { PromptTemplatesPanel } from '../components/PromptTemplatesPanel';
import { RagQualityPanel } from '../components/RagQualityPanel';
import type { PromptTemplate, RagQualityAnalytics } from '../types/api';

describe('RagQualityPanel', () => {
  it('renders clear empty states when no telemetry or knowledge gaps exist', () => {
    const emptyAnalytics: RagQualityAnalytics = {
      tenantSlug: 'tenant-alpha',
      totalQueries: 0,
      totalFeedback: 0,
      positiveFeedback: 0,
      negativeFeedback: 0,
      satisfactionRatePercent: 0,
      averageGroundingScore: 0,
      averageTopRrfScore: 0,
      templateMetrics: [],
      documentMetrics: [],
      knowledgeGaps: [],
    };

    render(
      <RagQualityPanel
        analytics={emptyAnalytics}
        fromDate=""
        toDate=""
        onDateRangeChange={vi.fn()}
      />,
    );

    expect(screen.getByText(/No prompt template executions recorded/i)).toBeInTheDocument();
    expect(screen.getByText(/No document feedback recorded/i)).toBeInTheDocument();
    expect(screen.getByText(/No knowledge gaps detected/i)).toBeInTheDocument();
  });

  it('displays KPIs, template/document helpfulness, knowledge gaps, and applies date filters', () => {
    const onDateRangeChange = vi.fn();
    const analytics: RagQualityAnalytics = {
      tenantSlug: 'tenant-alpha',
      totalQueries: 12,
      totalFeedback: 4,
      positiveFeedback: 3,
      negativeFeedback: 1,
      satisfactionRatePercent: 75,
      averageGroundingScore: 0.91,
      averageTopRrfScore: 0.0312,
      templateMetrics: [
        {
          templateId: 'tpl-1',
          templateName: 'sla-check',
          executionCount: 5,
          positiveFeedback: 3,
          negativeFeedback: 0,
          satisfactionRatePercent: 100,
          averageGroundingScore: 0.96,
        },
      ],
      documentMetrics: [
        {
          documentId: 'doc-1',
          title: 'Zero-Trust Policy',
          citationCount: 8,
          positiveFeedback: 3,
          negativeFeedback: 1,
          satisfactionRatePercent: 75,
        },
      ],
      knowledgeGaps: [
        {
          queryText: 'Legacy billing export format',
          occurrenceCount: 3,
          negativeFeedbackCount: 2,
          averageTopRrfScore: 0.011,
          averageGroundingScore: 0.42,
          reason: 'Repeated negative feedback; Low Hybrid RRF score',
          lastAskedAt: '2026-12-25T12:00:00Z',
        },
      ],
    };

    render(
      <RagQualityPanel
        analytics={analytics}
        fromDate="2026-12-01"
        toDate="2026-12-25"
        onDateRangeChange={onDateRangeChange}
      />,
    );

    expect(screen.getByText('75.0%')).toBeInTheDocument();
    expect(screen.getByText('91.0%')).toBeInTheDocument();
    expect(screen.getByText('sla-check')).toBeInTheDocument();
    expect(screen.getByText('Zero-Trust Policy')).toBeInTheDocument();
    expect(screen.getByText('Legacy billing export format')).toBeInTheDocument();
    expect(screen.getByText(/Repeated negative feedback/i)).toBeInTheDocument();

    fireEvent.change(screen.getByLabelText('From Date'), { target: { value: '2026-12-10' } });
    fireEvent.change(screen.getByLabelText('To Date'), { target: { value: '2026-12-24' } });
    fireEvent.click(screen.getByRole('button', { name: 'Apply Filter' }));

    expect(onDateRangeChange).toHaveBeenCalledWith('2026-12-10', '2026-12-24');

    fireEvent.click(screen.getByRole('button', { name: 'Clear' }));
    expect(onDateRangeChange).toHaveBeenCalledWith('', '');
  });
});

describe('PromptTemplatesPanel', () => {
  const sampleTemplates: PromptTemplate[] = [
    {
      id: 'tpl-1',
      name: 'sla-check',
      description: 'Verify uptime SLA for a service',
      templateText: 'What is the uptime SLA for {{service}}?',
      variables: ['service'],
      defaultTopK: 5,
      defaultTags: ['sla'],
      createdAt: '2026-12-24T10:00:00Z',
      updatedAt: '2026-12-24T10:00:00Z',
    },
  ];

  it('renders empty state when tenant has no prompt templates', () => {
    render(
      <PromptTemplatesPanel
        templates={[]}
        onCreateTemplate={vi.fn()}
        onDeleteTemplate={vi.fn()}
        onExecuteTemplate={vi.fn()}
      />,
    );

    expect(screen.getByText(/No prompt templates configured/i)).toBeInTheDocument();
  });

  it('creates, executes with variables, and deletes prompt templates', async () => {
    const onCreateTemplate = vi.fn().mockResolvedValue(undefined);
    const onDeleteTemplate = vi.fn();
    const onExecuteTemplate = vi.fn().mockResolvedValue(undefined);

    render(
      <PromptTemplatesPanel
        templates={sampleTemplates}
        onCreateTemplate={onCreateTemplate}
        onDeleteTemplate={onDeleteTemplate}
        onExecuteTemplate={onExecuteTemplate}
      />,
    );

    fireEvent.change(screen.getByLabelText('Template Name'), { target: { value: 'audit-policy' } });
    fireEvent.change(screen.getByLabelText('Template Text'), {
      target: { value: 'Summarize {{policy}} retention rules' },
    });
    fireEvent.click(screen.getByRole('button', { name: 'Create Template' }));

    await waitFor(() => {
      expect(onCreateTemplate).toHaveBeenCalledWith({
        name: 'audit-policy',
        templateText: 'Summarize {{policy}} retention rules',
        description: undefined,
        defaultTopK: 5,
      });
    });

    const serviceVarInput = screen.getByLabelText('Variable service for sla-check');
    fireEvent.change(serviceVarInput, { target: { value: 'payments-api' } });
    fireEvent.click(screen.getByRole('button', { name: 'Run sla-check' }));

    await waitFor(() => {
      expect(onExecuteTemplate).toHaveBeenCalledWith('tpl-1', { service: 'payments-api' });
    });

    fireEvent.click(screen.getByRole('button', { name: 'Delete sla-check' }));
    expect(onDeleteTemplate).toHaveBeenCalledWith('tpl-1');
  });
});
