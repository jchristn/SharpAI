import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { ConfirmModal, CopyButton, StatusBadge } from '../../components/ui';
import type { ExecuteResult } from '../../api/ApiClient';
import { explorerOperations as operations, isMultipart } from '../../api/explorerOperations';
import type { ExplorerOperation } from '../../api/explorerOperations';
import { buildFormData, multipartCurl, multipartField, multipartReady, shellQuote } from '../../api/multipart';
import type { MultipartField, MultipartFieldKind } from '../../api/multipart';
import { formatBytes } from '../../i18n/format';
import { useApi } from '../ApiProvider';
import { Icon } from '../Icon';
import { ApiExplorerResponse } from './ApiExplorerResponse';

function defaultFields(operation: ExplorerOperation): MultipartField[] {
  return (operation.multipart ?? []).map(multipartField);
}

/** Key/value and file fields for a multipart/form-data request body. */
function MultipartEditor({ fields, disabled, onChange }: { fields: MultipartField[]; disabled: boolean; onChange: (fields: MultipartField[]) => void }): JSX.Element {
  const { t, i18n } = useTranslation();
  const change = (id: string, patch: Partial<MultipartField>): void => onChange(fields.map(field => field.id === id ? { ...field, ...patch } : field));
  const add = (kind: MultipartFieldKind): void => onChange([...fields, multipartField({ name: '', kind })]);
  return <fieldset className="sa-multipart" disabled={disabled}>
    <legend>{t('apiExplorer.formFields')}</legend>
    {fields.map(field => <div key={field.id} className="sa-multipart__row">
      <label className="sa-filterbar__field"><span>{t('apiExplorer.fieldName')}</span><input value={field.name} onChange={event => change(field.id, { name: event.target.value })} /></label>
      {field.kind === 'text'
        ? <label className="sa-filterbar__field"><span>{t('apiExplorer.fieldValue')}</span><input value={field.value} onChange={event => change(field.id, { value: event.target.value })} /></label>
        : <label className="sa-filterbar__field"><span>{t('apiExplorer.fieldFile')}</span><input type="file" onChange={event => change(field.id, { file: event.target.files?.[0] ?? null })} />
            <small className="sa-multipart__file">{field.file ? `${field.file.name} · ${formatBytes(field.file.size, i18n.language)}` : t('apiExplorer.noFile')}</small></label>}
      <button type="button" className="sa-btn sa-btn--ghost sa-btn--icon" aria-label={t('apiExplorer.removeField', { name: field.name || field.kind })} onClick={() => onChange(fields.filter(item => item.id !== field.id))}><Icon name="trash" /></button>
    </div>)}
    <div className="sa-multipart__actions">
      <button type="button" className="sa-btn" onClick={() => add('text')}>{t('apiExplorer.addTextField')}</button>
      <button type="button" className="sa-btn" onClick={() => add('file')}>{t('apiExplorer.addFileField')}</button>
    </div>
  </fieldset>;
}

/** A request workbench backed by the checked-in server operation catalog. */
export function ApiExplorerView(): JSX.Element {
  const { t } = useTranslation();
  const api = useApi();
  const [index, setIndex] = useState(operations.findIndex(op => op.path === '/health'));
  const selected = operations[index];
  const [path, setPath] = useState('/health');
  const [body, setBody] = useState('');
  const [fields, setFields] = useState<MultipartField[]>([]);
  const [parameters, setParameters] = useState<Record<string,string>>({});
  const [error, setError] = useState<string | null>(null);
  const [running, setRunning] = useState(false);
  const [result, setResult] = useState<ExecuteResult | null>(null);
  const [confirm, setConfirm] = useState(false);
  const multipart = selected.method !== 'GET' && isMultipart(selected);
  const resolvedPath = path.replace(/\{([^}]+)\}/g, (_, key: string) => encodeURIComponent(parameters[key] ?? ''));
  const parameterNames = Array.from(path.matchAll(/\{([^}]+)\}/g), match => match[1]);
  const url = window.location.origin + resolvedPath;
  const curl = multipart
    ? multipartCurl(selected.method, url, fields)
    : `curl -X ${selected.method} ${shellQuote(url)} -H "Authorization: Bearer $SHARPAI_BEARER_TOKEN"${body ? ` -H 'Content-Type: application/json' --data-raw ${shellQuote(body)}` : ''}`;

  const run = async (): Promise<void> => {
    setRunning(true); setError(null); setResult(null);
    try { setResult(await api.execute(selected.method, resolvedPath, selected.method === 'GET' ? undefined : multipart ? buildFormData(fields) : body || undefined)); }
    catch { setError(t('apiExplorer.requestError')); }
    finally { setRunning(false); }
  };
  const send = (): void => {
    if (!resolvedPath.startsWith('/') || parameterNames.some(key => !parameters[key]?.trim())) { setError(t('apiExplorer.invalidPath')); return; }
    if (multipart) { if (!multipartReady(fields)) { setError(t('apiExplorer.missingFile')); return; } }
    else if (body) { try { JSON.parse(body); } catch { setError(t('apiExplorer.invalidBody')); return; } }
    if (selected.method === 'DELETE') setConfirm(true); else void run();
  };
  return <div>
    <h1 className="sa-page__title">{t('apiExplorer.title')}</h1>
    <p className="sa-heading-description">{t('apiExplorer.description')}</p>
    <label className="sa-filterbar__field sa-operation-picker"><span>{t('apiExplorer.operation')}</span>
      <select value={index} disabled={running} onChange={event => { const next = Number(event.target.value); setIndex(next); setPath(operations[next].path); setParameters({}); setBody(operations[next].example ? JSON.stringify(operations[next].example, null, 2) : ''); setFields(defaultFields(operations[next])); setResult(null); setError(null); }}>
        {Array.from(new Set(operations.map(op => op.tag))).map(tag => <optgroup key={tag} label={t(`apiGroups.${tag}`)}>{operations.map((op,i) => op.tag === tag && <option key={i} value={i}>{op.method} {op.path}</option>)}</optgroup>)}
      </select>
    </label>
    <form className="sa-kpi" onSubmit={event => { event.preventDefault(); send(); }}>
      <div style={{ display:'flex',gap:10,alignItems:'center',flexWrap:'wrap' }}><StatusBadge tone="info">{selected.method}</StatusBadge><code>{selected.path}</code></div>
      <p>{t(`apiOperations.${selected.method} ${selected.path}`)}</p>
      <label className="sa-filterbar__field"><span>{t('apiExplorer.path')}</span><input value={path} onChange={event => setPath(event.target.value)} required disabled={running} /></label>
      {parameterNames.map(key => <label key={key} className="sa-filterbar__field" style={{ marginTop:12 }}><span>{t('apiExplorer.pathParameter', {name:key})}</span><input required value={parameters[key] ?? ''} onChange={event => setParameters({...parameters,[key]:event.target.value})} disabled={running} /></label>)}
      {multipart
        ? <MultipartEditor fields={fields} disabled={running} onChange={setFields} />
        : selected.method !== 'GET' && <label className="sa-filterbar__field" style={{ marginTop:16 }}><span>{t('apiExplorer.requestBody')}</span><textarea className="sa-json" rows={8} value={body} onChange={event => setBody(event.target.value)} disabled={running} /></label>}
      <div className="sa-request-actions"><button className="sa-btn sa-btn--primary" disabled={running}>{running ? t('apiExplorer.sending') : t('apiExplorer.send')}</button><code className="sa-json">{curl}</code><CopyButton value={curl} label={t('apiExplorer.copyCurl')} /></div>
      {error && <p role="alert" style={{color:'var(--sa-danger)'}}>{error}</p>}
      {result && <ApiExplorerResponse result={result} />}
    </form>
    <ConfirmModal open={confirm} title={t('apiExplorer.confirmTitle')} message={t('apiExplorer.confirmMessage')} danger confirmLabel={t('apiExplorer.send')} onConfirm={() => {setConfirm(false);void run();}} onCancel={() => setConfirm(false)} />
  </div>;
}
