import { lazy, Suspense, useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { ApiError } from '../../api/ApiClient';
import type { FileObject } from '../../api/files';
import { fileErrorKey, saveBlob } from '../../api/files';
import { CopyButton, JsonViewer, Modal } from '../../components/ui';
import { formatBytes } from '../../i18n/format';
import { useApi } from '../ApiProvider';
import { Icon } from '../Icon';

const ChatMarkdown = lazy(() => import('./ChatMarkdown'));

/** Largest file the View modal reads into the page; bigger files offer a download instead. */
export const MAX_PREVIEW_BYTES = 2 * 1024 * 1024;

export type PreviewKind = 'markdown' | 'json' | 'jsonl' | 'text' | 'image' | 'none';

const TEXT_EXTENSIONS = new Set(['txt', 'csv', 'tsv', 'log', 'xml', 'yaml', 'yml', 'toml', 'ini', 'cfg', 'conf', 'env', 'html', 'htm', 'css', 'js', 'mjs', 'cjs', 'jsx', 'ts', 'tsx', 'py', 'cs', 'java', 'go', 'rs', 'rb', 'php', 'c', 'h', 'cpp', 'hpp', 'swift', 'kt', 'sh', 'ps1', 'sql', 'srt', 'vtt']);
const IMAGE_EXTENSIONS = new Set(['png', 'jpg', 'jpeg', 'gif', 'webp', 'svg', 'bmp']);

/** Chooses how a stored file renders from its name and, when the server sent one, its content type. */
export function previewKind(filename: string, contentType?: string): PreviewKind {
  const extension = filename.includes('.') ? filename.split('.').pop()!.toLowerCase() : '';
  const type = (contentType ?? '').toLowerCase();
  if (extension === 'md' || extension === 'markdown' || type.includes('markdown')) return 'markdown';
  if (extension === 'jsonl' || extension === 'ndjson' || type.includes('jsonl') || type.includes('ndjson')) return 'jsonl';
  if (extension === 'json' || type.includes('json')) return 'json';
  if (IMAGE_EXTENSIONS.has(extension) || type.startsWith('image/')) return 'image';
  if (TEXT_EXTENSIONS.has(extension) || type.startsWith('text/') || type.includes('xml') || type.includes('yaml') || type.includes('javascript')) return 'text';
  return 'none';
}

interface Loaded { kind: PreviewKind; text?: string; url?: string; blob: Blob; error?: string }

/** The Files page View modal: renders text, Markdown, JSON, JSON Lines and images; anything else offers a download. */
export function FilePreview({ file, onClose }: { file: FileObject | null; onClose: () => void }): JSX.Element | null {
  const { t, i18n } = useTranslation();
  const api = useApi();
  const [loaded, setLoaded] = useState<Loaded | null>(null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    if (!file) return;
    let active = true;
    let url: string | undefined;
    setLoaded(null); setError(null);
    const guess = previewKind(file.filename);
    if (file.bytes > MAX_PREVIEW_BYTES) { setError(t('files.previewTooLarge', { size: formatBytes(MAX_PREVIEW_BYTES, i18n.language) })); return; }
    api.downloadFile(file.id).then(async result => {
      const kind = guess === 'none' ? previewKind(file.filename, result.blob.type) : guess;
      if (kind === 'image') { url = URL.createObjectURL(result.blob); if (active) setLoaded({ kind, url, blob: result.blob }); return; }
      const text = kind === 'none' ? undefined : await result.blob.text();
      if (active) setLoaded({ kind, text, blob: result.blob });
    }).catch(err => {
      if (!active) return;
      const key = err instanceof ApiError ? fileErrorKey(err.status) : null;
      setError(key ? t(key) : err instanceof Error ? err.message : t('files.errors.network'));
    });
    return () => { active = false; if (url) URL.revokeObjectURL(url); };
  }, [api, file, i18n.language, t]);

  if (!file) return null;

  const body = (): JSX.Element => {
    if (error) return <p role="alert" className="sa-error">{error}</p>;
    if (!loaded) return <p>{t('common.loading')}</p>;
    if (loaded.kind === 'none') return <p className="sa-heading-description">{t('files.previewUnsupported')}</p>;
    if (loaded.kind === 'image') return <img className="sa-file-preview__image" src={loaded.url} alt={file.filename} />;
    const text = loaded.text ?? '';
    if (loaded.kind === 'markdown') return <div className="sa-file-preview__markdown sa-chat-content"><Suspense fallback={<pre>{text}</pre>}><ChatMarkdown text={text} /></Suspense></div>;
    if (loaded.kind === 'json') {
      try { return <JsonViewer value={JSON.parse(text) as unknown} />; } catch { return <pre className="sa-file-preview__text">{text}</pre>; }
    }
    if (loaded.kind === 'jsonl') {
      const lines = text.split(/\r?\n/).filter(line => line.trim());
      try { return <JsonViewer value={lines.map(line => JSON.parse(line) as unknown)} />; } catch { return <pre className="sa-file-preview__text">{text}</pre>; }
    }
    return <pre className="sa-file-preview__text">{text}</pre>;
  };

  return <Modal open title={file.filename} onClose={onClose} wide className="sa-file-preview" footer={<>
    <span className="sa-file-preview__meta">{formatBytes(file.bytes, i18n.language)} · <code>{file.purpose}</code></span>
    {loaded?.text !== undefined && <CopyButton value={loaded.text} />}
    <button type="button" className="sa-btn" disabled={!loaded} onClick={() => loaded && saveBlob(loaded.blob, file.filename || `${file.id}.bin`)}><Icon name="download" />{t('files.downloadAction')}</button>
    <button type="button" className="sa-btn sa-btn--primary" onClick={onClose}>{t('text.close')}</button>
  </>}>
    {body()}
  </Modal>;
}
