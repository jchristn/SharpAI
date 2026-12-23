import { useCallback, useEffect, useRef, useState } from 'react';
import type { DragEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { ApiError } from '../../api/ApiClient';
import { DEFAULT_FILE_PURPOSE, FILE_PURPOSES, fileErrorKey, saveBlob } from '../../api/files';
import type { FileObject } from '../../api/files';
import { ActionMenu, ConfirmModal, CopyableId, DataTable } from '../../components/ui';
import { copyToClipboard } from '../../components/ui/clipboard';
import { FilePreview } from './FilePreview';
import type { Column } from '../../components/ui';
import { formatBytes, formatDateTime } from '../../i18n/format';
import { useApi } from '../ApiProvider';
import { Icon } from '../Icon';

const PAGE_SIZE = 100;
const OTHER = '__other__';

interface UploadItem {
  key: string;
  name: string;
  loaded: number;
  total: number;
  status: 'uploading' | 'done' | 'error';
  error?: string;
}

/** OpenAI-compatible file storage: drag-and-drop upload with progress, purpose filter, download, and delete. */
export function FilesView(): JSX.Element {
  const { t, i18n } = useTranslation();
  const api = useApi();
  const input = useRef<HTMLInputElement>(null);
  const sequence = useRef(0);
  const [rows, setRows] = useState<FileObject[]>([]);
  const [hasMore, setHasMore] = useState(false);
  const [loading, setLoading] = useState(false);
  const [loadingMore, setLoadingMore] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [actionError, setActionError] = useState<string | null>(null);
  const [filter, setFilter] = useState('');
  const [purposeChoice, setPurposeChoice] = useState(DEFAULT_FILE_PURPOSE);
  const [customPurpose, setCustomPurpose] = useState('');
  const [uploads, setUploads] = useState<UploadItem[]>([]);
  const [dragging, setDragging] = useState(false);
  const [confirm, setConfirm] = useState<FileObject | null>(null);
  const [viewing, setViewing] = useState<FileObject | null>(null);
  const [seenPurposes, setSeenPurposes] = useState<string[]>([]);

  const describe = useCallback((err: unknown): string => {
    if (err instanceof ApiError) {
      const key = fileErrorKey(err.status);
      return key ? t(key) : `${err.status}: ${err.message}`;
    }
    return err instanceof Error ? err.message : t('files.errors.network');
  }, [t]);

  const remember = useCallback((list: FileObject[]): void => {
    setSeenPurposes(current => Array.from(new Set([...current, ...list.map(file => file.purpose).filter(Boolean)])));
  }, []);

  const load = useCallback(async (): Promise<void> => {
    setLoading(true); setError(null);
    try {
      const list = await api.listFiles({ purpose: filter || undefined, limit: PAGE_SIZE, order: 'desc' });
      const data = list.data ?? [];
      setRows(data); setHasMore(list.has_more === true); remember(data);
    } catch (err) {
      setRows([]); setHasMore(false);
      setError(err instanceof ApiError && fileErrorKey(err.status) ? describe(err) : `${t('files.loadError')} ${describe(err)}`);
    } finally { setLoading(false); }
  }, [api, filter, describe, remember, t]);

  useEffect(() => { void load(); }, [load]);

  const loadMore = async (): Promise<void> => {
    const after = rows[rows.length - 1]?.id;
    if (!after) return;
    setLoadingMore(true); setActionError(null);
    try {
      const list = await api.listFiles({ purpose: filter || undefined, limit: PAGE_SIZE, order: 'desc', after });
      const data = list.data ?? [];
      setRows(current => [...current, ...data.filter(file => !current.some(row => row.id === file.id))]);
      setHasMore(list.has_more === true); remember(data);
    } catch (err) { setActionError(describe(err)); }
    finally { setLoadingMore(false); }
  };

  const purpose = (purposeChoice === OTHER ? customPurpose : purposeChoice).trim();

  const update = (key: string, change: Partial<UploadItem>): void => {
    setUploads(current => current.map(item => item.key === key ? { ...item, ...change } : item));
  };

  const upload = async (files: File[]): Promise<void> => {
    if (!files.length) return;
    if (!purpose) { setActionError(t('files.errors.missingPurpose')); return; }
    setActionError(null);
    const items: UploadItem[] = files.map(file => { sequence.current += 1; return { key: `upload-${sequence.current}`, name: file.name, loaded: 0, total: file.size, status: 'uploading' }; });
    setUploads(current => [...items, ...current.filter(item => item.status === 'uploading')]);
    let succeeded = false;
    for (let index = 0; index < files.length; index++) {
      const item = items[index];
      try {
        await api.uploadFile(files[index], files[index].name, purpose, { onProgress: progress => update(item.key, { loaded: progress.loaded, total: progress.total || item.total }) });
        update(item.key, { status: 'done', loaded: item.total });
        succeeded = true;
      } catch (err) {
        update(item.key, { status: 'error', error: describe(err) });
      }
    }
    if (succeeded) void load();
  };

  const download = async (file: FileObject): Promise<void> => {
    setActionError(null);
    try { const result = await api.downloadFile(file.id); saveBlob(result.blob, file.filename || `${file.id}.bin`); }
    catch (err) { setActionError(t('files.downloadFailed', { name: file.filename, error: describe(err) })); }
  };

  const remove = async (): Promise<void> => {
    const file = confirm;
    setConfirm(null);
    if (!file) return;
    setActionError(null);
    try { await api.deleteFile(file.id); setRows(current => current.filter(row => row.id !== file.id)); }
    catch (err) { setActionError(t('files.deleteFailed', { name: file.filename, error: describe(err) })); }
  };

  const onDragOver = (event: DragEvent<HTMLDivElement>): void => {
    if (!Array.from(event.dataTransfer.types).includes('Files')) return;
    event.preventDefault(); event.dataTransfer.dropEffect = 'copy';
    if (!dragging) setDragging(true);
  };
  const onDrop = (event: DragEvent<HTMLDivElement>): void => {
    event.preventDefault(); setDragging(false);
    void upload(Array.from(event.dataTransfer.files));
  };

  const filterOptions = Array.from(new Set([...FILE_PURPOSES, ...seenPurposes]));
  const columns: Column<FileObject>[] = [
    { key: 'filename', width: '30%', required: true, header: t('files.colFilename'), render: row => <button type="button" className="sa-link-button sa-files-name" title={t('files.viewFile', { name: row.filename })} onClick={() => setViewing(row)}>{row.filename}</button> },
    { key: 'id', width: '24%', header: t('files.colId'), render: row => <CopyableId value={row.id} truncateTo={14} /> },
    { key: 'size', width: '10%', header: t('files.colSize'), render: row => formatBytes(row.bytes, i18n.language) },
    { key: 'purpose', width: '13%', header: t('files.colPurpose'), render: row => <code>{row.purpose}</code> },
    { key: 'created', width: '17%', header: t('files.colCreated'), render: row => formatDateTime(row.created_at * 1000, i18n.language) },
    { key: 'actions', width: '6%', header: '', render: row => <div className="sa-files-actions"><ActionMenu label={t('files.actionsFor', { name: row.filename })} items={[
      { label: t('files.viewAction'), help: t('files.viewFile', { name: row.filename }), onClick: () => setViewing(row) },
      { label: t('files.downloadAction'), help: t('files.download', { name: row.filename }), onClick: () => void download(row) },
      { label: t('files.copyId'), onClick: () => void copyToClipboard(row.id) },
      { label: t('common.delete'), danger: true, help: t('files.delete', { name: row.filename }), onClick: () => setConfirm(row) },
    ]} /></div> },
  ];

  return <div className="sa-files-page">
    <div className="sa-page__toolbar">
      <div><h1 className="sa-page__title">{t('files.title')}</h1><p className="sa-heading-description">{t('files.description')}</p></div>
      <div style={{ display: 'flex', gap: 'var(--sa-space-2)', alignItems: 'flex-end', flexWrap: 'wrap' }}>
        <label className="sa-filterbar__field"><span className="sa-filterbar__label">{t('files.filterPurpose')}</span>
          <select value={filter} onChange={event => setFilter(event.target.value)}>
            <option value="">{t('files.allPurposes')}</option>
            {filterOptions.map(option => <option key={option} value={option}>{option}</option>)}
          </select>
        </label>
        <button type="button" className="sa-btn sa-btn--icon" onClick={() => void load()} disabled={loading} aria-label={t('common.refresh')}><Icon name="refresh" /></button>
      </div>
    </div>

    <section className={`sa-dropzone ${dragging ? 'sa-dropzone--active' : ''}`} aria-label={t('files.uploads')} onDragOver={onDragOver} onDragLeave={event => { if (!event.currentTarget.contains(event.relatedTarget as Node | null)) setDragging(false); }} onDrop={onDrop}>
      <span className="sa-dropzone__icon"><Icon name="upload" /></span>
      <div className="sa-dropzone__text"><strong>{t('files.dropzone')}</strong><small>{t('files.uploadHelp')}</small></div>
      <div className="sa-dropzone__controls">
        <label className="sa-inline-field"><span>{t('files.purpose')}</span>
          <select value={purposeChoice} onChange={event => setPurposeChoice(event.target.value)}>
            {FILE_PURPOSES.map(option => <option key={option} value={option}>{option}</option>)}
            <option value={OTHER}>{t('files.purposeOther')}</option>
          </select>
        </label>
        {purposeChoice === OTHER && <input className="sa-dropzone__custom" aria-label={t('files.customPurpose')} value={customPurpose} placeholder={t('files.customPurposePlaceholder')} onChange={event => setCustomPurpose(event.target.value)} />}
        <button type="button" className="sa-btn sa-btn--primary" onClick={() => input.current?.click()}>{t('files.choose')}</button>
        <input ref={input} type="file" multiple hidden aria-label={t('files.choose')} onChange={event => { const files = Array.from(event.target.files ?? []); event.target.value = ''; void upload(files); }} />
      </div>
    </section>

    {uploads.length > 0 && <ul className="sa-files-progress" aria-live="polite">
      {uploads.map(item => <li key={item.key}>
        <span>{item.status === 'uploading' ? t('files.uploading', { name: item.name }) : item.status === 'done' ? t('files.uploaded', { name: item.name }) : t('files.uploadFailed', { name: item.name, error: item.error ?? '' })}</span>
        {item.status === 'uploading'
          ? <span>{item.total > 0 ? new Intl.NumberFormat(i18n.language, { style: 'percent', maximumFractionDigits: 0 }).format(Math.min(1, item.loaded / item.total)) : ''}</span>
          : <button type="button" className="sa-btn sa-btn--ghost sa-btn--icon" aria-label={t('files.dismiss', { name: item.name })} onClick={() => setUploads(current => current.filter(entry => entry.key !== item.key))}><Icon name="close" /></button>}
        {item.status !== 'error' && <progress aria-label={t('files.progress', { name: item.name })} max={1} value={item.status === 'done' ? 1 : item.total > 0 ? item.loaded / item.total : undefined} />}
      </li>)}
    </ul>}

    {actionError && <p role="alert" className="sa-error">{actionError}</p>}

    <DataTable<FileObject>
      columns={columns}
      rows={rows}
      rowKey={row => row.id}
      tableId="files"
      loading={loading}
      error={error}
      emptyMessage={filter ? t('files.emptyFiltered') : t('files.empty')}
    />
    {hasMore && !loading && <div className="sa-files-more"><button type="button" className="sa-btn" disabled={loadingMore} onClick={() => void loadMore()}>{loadingMore ? t('common.loading') : t('files.loadMore')}</button></div>}

    <FilePreview file={viewing} onClose={() => setViewing(null)} />

    <ConfirmModal
      open={confirm !== null}
      title={t('files.deleteTitle')}
      message={confirm ? t('files.deleteConfirm', { name: confirm.filename, id: confirm.id }) : ''}
      confirmLabel={t('common.delete')}
      danger
      onConfirm={() => void remove()}
      onCancel={() => setConfirm(null)}
    />
  </div>;
}
