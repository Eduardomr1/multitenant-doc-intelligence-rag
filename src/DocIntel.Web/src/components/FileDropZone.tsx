import React, { useRef, useState } from 'react';

export interface LoadedFilePayload {
  title: string;
  content: string;
  contentType: string;
}

export interface FileDropZoneProps {
  onFileLoaded: (file: LoadedFilePayload) => void;
  disabled?: boolean;
}

const ACCEPTED_EXTENSIONS = '.md,.txt,.json,.csv,.tsv';

function deriveTitle(fileName: string): string {
  const lastDot = fileName.lastIndexOf('.');
  if (lastDot <= 0) {
    return fileName.trim();
  }
  return fileName.slice(0, lastDot).trim();
}

function deriveContentType(fileName: string): string {
  const lower = fileName.toLowerCase();
  if (lower.endsWith('.md') || lower.endsWith('.markdown')) {
    return 'text/markdown';
  }
  if (lower.endsWith('.json')) {
    return 'application/json';
  }
  if (lower.endsWith('.csv')) {
    return 'text/csv';
  }
  if (lower.endsWith('.tsv')) {
    return 'text/tab-separated-values';
  }
  return 'text/plain';
}

async function readFileAsText(file: File): Promise<string> {
  if (typeof file.text === 'function') {
    return file.text();
  }

  return new Promise<string>((resolve, reject) => {
    const reader = new FileReader();
    reader.onload = () => resolve(typeof reader.result === 'string' ? reader.result : '');
    reader.onerror = () => reject(reader.error ?? new Error('Failed to read file.'));
    reader.readAsText(file);
  });
}

export const FileDropZone: React.FC<FileDropZoneProps> = ({
  onFileLoaded,
  disabled = false,
}) => {
  const inputRef = useRef<HTMLInputElement | null>(null);
  const [isDragging, setIsDragging] = useState(false);
  const [loadedFileName, setLoadedFileName] = useState<string | null>(null);
  const [errorMessage, setErrorMessage] = useState<string | null>(null);

  const handleFile = async (file: File) => {
    try {
      setErrorMessage(null);
      const content = await readFileAsText(file);
      const title = deriveTitle(file.name);
      const contentType = deriveContentType(file.name);
      setLoadedFileName(file.name);
      onFileLoaded({ title, content, contentType });
    } catch (err) {
      setErrorMessage(err instanceof Error ? err.message : 'Unable to read selected file.');
    }
  };

  const handleClick = () => {
    if (disabled) return;
    inputRef.current?.click();
  };

  const handleKeyDown = (e: React.KeyboardEvent<HTMLDivElement>) => {
    if (disabled) return;
    if (e.key === 'Enter' || e.key === ' ') {
      e.preventDefault();
      inputRef.current?.click();
    }
  };

  const handleDragOver = (e: React.DragEvent<HTMLDivElement>) => {
    e.preventDefault();
    if (!disabled) {
      setIsDragging(true);
    }
  };

  const handleDragLeave = (e: React.DragEvent<HTMLDivElement>) => {
    e.preventDefault();
    setIsDragging(false);
  };

  const handleDrop = (e: React.DragEvent<HTMLDivElement>) => {
    e.preventDefault();
    setIsDragging(false);
    if (disabled) return;
    const file = e.dataTransfer?.files?.[0];
    if (file) {
      void handleFile(file);
    }
  };

  const handleInputChange = (e: React.ChangeEvent<HTMLInputElement>) => {
    if (disabled) return;
    const file = e.target.files?.[0];
    if (file) {
      void handleFile(file);
    }
    e.target.value = '';
  };

  const zoneClassName = [
    'file-drop-zone',
    isDragging ? 'file-drop-zone--dragging' : '',
    disabled ? 'file-drop-zone--disabled' : '',
  ]
    .filter(Boolean)
    .join(' ');

  return (
    <div className="field">
      <div
        role="button"
        tabIndex={disabled ? -1 : 0}
        aria-disabled={disabled}
        aria-label="Drop a document file here or click to browse"
        className={zoneClassName}
        onClick={handleClick}
        onKeyDown={handleKeyDown}
        onDragOver={handleDragOver}
        onDragLeave={handleDragLeave}
        onDrop={handleDrop}
        style={{
          border: `1.5px dashed ${isDragging ? 'var(--accent, #4f8cff)' : 'var(--border, #2a3558)'}`,
          borderRadius: '10px',
          padding: '1rem',
          textAlign: 'center',
          background: isDragging ? 'rgba(79, 140, 255, 0.1)' : 'var(--surface-alt, #1b2440)',
          cursor: disabled ? 'not-allowed' : 'pointer',
          opacity: disabled ? 0.6 : 1,
          transition: 'border-color 0.2s ease, background 0.2s ease',
        }}
      >
        <input
          ref={inputRef}
          type="file"
          accept={ACCEPTED_EXTENSIONS}
          disabled={disabled}
          aria-label="Upload document file"
          onChange={handleInputChange}
          style={{ display: 'none' }}
        />
        <div style={{ fontWeight: 600, fontSize: '0.9rem' }}>
          {isDragging ? 'Release to load document' : 'Drag & drop a file or click to browse'}
        </div>
        <div className="meta" style={{ marginTop: '0.25rem' }}>
          Supported formats: .md, .txt, .json, .csv, .tsv
        </div>
        {loadedFileName && (
          <div style={{ marginTop: '0.45rem' }}>
            <span className="badge">Loaded: {loadedFileName}</span>
          </div>
        )}
        {errorMessage && (
          <div role="alert" style={{ marginTop: '0.45rem', color: 'var(--danger, #ef4444)', fontSize: '0.82rem' }}>
            {errorMessage}
          </div>
        )}
      </div>
    </div>
  );
};
