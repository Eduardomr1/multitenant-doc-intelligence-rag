import React, { Fragment, useMemo } from 'react';

export interface CitationHighlighterProps {
  text: string;
  query: string;
}

const REGEX_META_CHARS = /[.*+?^${}()|[\]\\]/g;
const SURROUNDING_PUNCTUATION = /^[,.;:!?()"'[\]{}]+|[,.;:!?()"'[\]{}]+$/g;

function escapeRegExp(value: string): string {
  return value.replace(REGEX_META_CHARS, '\\$&');
}

function extractUniqueQueryTerms(query: string): string[] {
  const seen = new Set<string>();
  const terms: string[] = [];

  const addTerm = (candidate: string) => {
    if (candidate.length < 2) return;
    const key = candidate.toLowerCase();
    if (seen.has(key)) return;
    seen.add(key);
    terms.push(candidate);
  };

  for (const rawToken of query.trim().split(/\s+/)) {
    if (!rawToken) continue;
    addTerm(rawToken);
    const stripped = rawToken.replace(SURROUNDING_PUNCTUATION, '');
    if (stripped && stripped !== rawToken) {
      addTerm(stripped);
    }
  }

  // Match longer tokens first so compound terms take precedence over shorter substrings.
  terms.sort((a, b) => b.length - a.length);
  return terms;
}

export const CitationHighlighter: React.FC<CitationHighlighterProps> = ({ text, query }) => {
  const segments = useMemo(() => {
    if (!text) return [];
    const terms = extractUniqueQueryTerms(query);
    if (terms.length === 0) {
      return [{ value: text, highlighted: false }];
    }

    const pattern = terms.map(escapeRegExp).join('|');
    const splitter = new RegExp(`(${pattern})`, 'gi');
    const parts = text.split(splitter);

    return parts
      .map((part, index) => ({
        value: part,
        highlighted: index % 2 === 1,
      }))
      .filter((segment) => segment.value.length > 0);
  }, [text, query]);

  return (
    <span className="citation-highlighted">
      {segments.map((segment, idx) =>
        segment.highlighted ? (
          <mark key={idx} className="hl-token">
            {segment.value}
          </mark>
        ) : (
          <Fragment key={idx}>{segment.value}</Fragment>
        ),
      )}
    </span>
  );
};
