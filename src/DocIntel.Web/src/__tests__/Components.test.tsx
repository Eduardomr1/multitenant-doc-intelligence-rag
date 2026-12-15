import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import { AnalyticsPanel } from '../components/AnalyticsPanel';
import type { DailyAnalyticsPoint, TopDocumentCitation } from '../components/AnalyticsPanel';
import { CitationHighlighter } from '../components/CitationHighlighter';
import { FileDropZone } from '../components/FileDropZone';

describe('CitationHighlighter', () => {
  it('wraps matched query words (>= 2 chars) in mark.hl-token elements case-insensitively', () => {
    const { container } = render(
      <CitationHighlighter
        text="Zero-trust architecture enforces mTLS across every microservice."
        query="a zero-trust MTLS x mTLS"
      />,
    );

    const marks = Array.from(container.querySelectorAll('mark.hl-token'));
    expect(marks.map((el) => el.textContent)).toEqual(['Zero-trust', 'mTLS']);
    expect(container.textContent).toBe(
      'Zero-trust architecture enforces mTLS across every microservice.',
    );
  });

  it('safely escapes regex metacharacters in query and avoids raw HTML injection', () => {
    const { container } = render(
      <CitationHighlighter
        text="Services using C++ (v2.0) cost $100 with [p99] <script>alert(1)</script> metrics."
        query="C++ (v2.0) $100 [p99] .*"
      />,
    );

    const marks = Array.from(container.querySelectorAll('mark.hl-token'));
    expect(marks.map((el) => el.textContent)).toEqual(['C++', '(v2.0)', '$100', '[p99]']);
    expect(container.querySelector('script')).toBeNull();
    expect(container.textContent).toContain('<script>alert(1)</script>');
  });

  it('renders plain text with no marks when query is empty or has only single-char tokens', () => {
    const { container } = render(
      <CitationHighlighter text="Plain citation snippet." query="a b ?" />,
    );

    expect(container.querySelectorAll('mark')).toHaveLength(0);
    expect(screen.getByText('Plain citation snippet.')).toBeInTheDocument();
  });
});

describe('FileDropZone', () => {
  it('handles .md file selection and invokes onFileLoaded with derived title and text/markdown', async () => {
    const onFileLoaded = vi.fn();
    render(<FileDropZone onFileLoaded={onFileLoaded} />);

    const input = screen.getByLabelText('Upload document file') as HTMLInputElement;
    const mdFile = new File(['# Architecture\nZero-trust details.'], 'zero-trust-spec.md', {
      type: '',
    });

    fireEvent.change(input, { target: { files: [mdFile] } });

    await waitFor(() => {
      expect(onFileLoaded).toHaveBeenCalledWith({
        title: 'zero-trust-spec',
        content: '# Architecture\nZero-trust details.',
        contentType: 'text/markdown',
      });
    });

    expect(screen.getByText('Loaded: zero-trust-spec.md')).toBeInTheDocument();
  });

  it('handles .csv file selection and derives title and text/csv MIME type', async () => {
    const onFileLoaded = vi.fn();
    render(<FileDropZone onFileLoaded={onFileLoaded} />);

    const input = screen.getByLabelText('Upload document file') as HTMLInputElement;
    const csvContent = 'tenant,tokens\nalpha,1200\nbeta,850';
    const csvFile = new File([csvContent], 'q4.usage.report.csv', { type: 'text/csv' });

    fireEvent.change(input, { target: { files: [csvFile] } });

    await waitFor(() => {
      expect(onFileLoaded).toHaveBeenCalledWith({
        title: 'q4.usage.report',
        content: csvContent,
        contentType: 'text/csv',
      });
    });
  });

  it('handles drag-and-drop for .json and .tsv files and respects disabled state', async () => {
    const onFileLoaded = vi.fn();
    const { rerender } = render(<FileDropZone onFileLoaded={onFileLoaded} />);

    const dropZone = screen.getByRole('button', {
      name: /Drop a document file here or click to browse/i,
    });

    const jsonFile = new File(['{"service":"rag"}'], 'manifest.json', {
      type: 'application/json',
    });

    fireEvent.dragOver(dropZone);
    expect(screen.getByText('Release to load document')).toBeInTheDocument();

    fireEvent.drop(dropZone, {
      dataTransfer: { files: [jsonFile] },
    });

    await waitFor(() => {
      expect(onFileLoaded).toHaveBeenCalledWith({
        title: 'manifest',
        content: '{"service":"rag"}',
        contentType: 'application/json',
      });
    });

    const tsvFile = new File(['id\tscore\n1\t0.98'], 'scores.tsv', { type: '' });
    fireEvent.drop(dropZone, {
      dataTransfer: { files: [tsvFile] },
    });

    await waitFor(() => {
      expect(onFileLoaded).toHaveBeenCalledWith({
        title: 'scores',
        content: 'id\tscore\n1\t0.98',
        contentType: 'text/tab-separated-values',
      });
    });

    onFileLoaded.mockClear();
    rerender(<FileDropZone onFileLoaded={onFileLoaded} disabled />);

    const ignoredFile = new File(['ignored'], 'notes.txt', { type: 'text/plain' });
    fireEvent.drop(dropZone, {
      dataTransfer: { files: [ignoredFile] },
    });

    expect(onFileLoaded).not.toHaveBeenCalled();
  });
});

describe('AnalyticsPanel', () => {
  it('renders pure-SVG bars, top cited documents, and cache hit rate pill', () => {
    const dailySeries: DailyAnalyticsPoint[] = [
      { date: '2026-12-10', queryCount: 12, tokensConsumed: 4200, avgLatencyMs: 14.5 },
      { date: '2026-12-11', queryCount: 18, tokensConsumed: 7800, avgLatencyMs: 11.2 },
      { date: '2026-12-12', queryCount: 9, tokensConsumed: 3100, avgLatencyMs: 16.0 },
    ];
    const topDocuments: TopDocumentCitation[] = [
      { documentId: 'doc-1', title: 'Security Runbook', citationCount: 14 },
      { documentId: 'doc-2', title: 'API Rate Limiting Guide', citationCount: 6 },
    ];

    const { container } = render(
      <AnalyticsPanel
        dailySeries={dailySeries}
        topDocuments={topDocuments}
        cacheHitRatePercent={68.4}
      />,
    );

    const chart = screen.getByRole('img', { name: 'Daily token usage bar chart' });
    expect(chart).toBeInTheDocument();

    const bars = container.querySelectorAll('rect.analytics-bar');
    expect(bars).toHaveLength(3);
    expect(bars[1]).toHaveAttribute('data-date', '2026-12-11');
    expect(bars[1]).toHaveAttribute('data-tokens', '7800');

    expect(screen.getByText('Cache Hit: 68.4%')).toBeInTheDocument();
    expect(screen.getByText('Security Runbook')).toBeInTheDocument();
    expect(screen.getByText('14 citations')).toBeInTheDocument();
    expect(screen.getByText('API Rate Limiting Guide')).toBeInTheDocument();
    expect(screen.getByText('6 citations')).toBeInTheDocument();
  });

  it('renders empty states cleanly when dailySeries and topDocuments are empty', () => {
    const { container } = render(<AnalyticsPanel dailySeries={[]} topDocuments={[]} />);

    expect(screen.getByText('No daily usage telemetry recorded yet.')).toBeInTheDocument();
    expect(screen.getByText('No document citations recorded yet.')).toBeInTheDocument();
    expect(container.querySelectorAll('rect.analytics-bar')).toHaveLength(0);
    expect(screen.queryByText(/Cache Hit:/i)).not.toBeInTheDocument();
  });

  it('handles zero-token daily points without producing NaN SVG geometry', () => {
    const dailySeries: DailyAnalyticsPoint[] = [
      { date: '2026-12-13', queryCount: 0, tokensConsumed: 0, avgLatencyMs: 0 },
    ];

    const { container } = render(
      <AnalyticsPanel dailySeries={dailySeries} topDocuments={[]} cacheHitRatePercent={0} />,
    );

    const bar = container.querySelector('rect.analytics-bar');
    expect(bar).not.toBeNull();
    expect(bar?.getAttribute('height')).toBe('0');
    expect(bar?.getAttribute('y')).not.toBe('NaN');
    expect(screen.getByText('Cache Hit: 0.0%')).toBeInTheDocument();
  });
});
