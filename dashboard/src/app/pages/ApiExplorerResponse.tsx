import { useState } from 'react';
import type { KeyboardEvent } from 'react';
import { useTranslation } from 'react-i18next';
import type { ExecuteHeader, ExecuteResult } from '../../api/ApiClient';
import { CopyButton, StatusBadge, toneForHttpStatus } from '../../components/ui';
import { formatBytes, formatDateTime, formatDurationMs, formatNumber } from '../../i18n/format';
import { saveBlob } from '../../api/files';
import { Icon } from '../Icon';

type ResponseTab = 'response' | 'headers';

interface MetadataItem {
  key: string;
  label: string;
  value: string;
  title?: string;
}

function headerValue(headers: ExecuteHeader[], name: string): string | undefined {
  return headers.find(header => header.name.toLowerCase() === name)?.value;
}

function formatBody(result: ExecuteResult): string {
  if (result.binary || result.text.length === 0) return '';
  if (typeof result.body === 'string') return result.text;
  try { return JSON.stringify(result.body, null, 2); } catch { return result.text; }
}

function describeBody(result: ExecuteResult): string | undefined {
  if (Array.isArray(result.body)) return String(result.body.length);
  if (result.body && typeof result.body === 'object') {
    const arrays = Object.values(result.body as Record<string, unknown>).filter(Array.isArray);
    if (arrays.length === 1) return String((arrays[0] as unknown[]).length);
  }
  return undefined;
}

/** Renders the outcome of an API Explorer request: a metadata strip plus Response and Headers tabs. */
export function ApiExplorerResponse({ result }: { result: ExecuteResult }): JSX.Element {
  const { t, i18n } = useTranslation();
  const [tab, setTab] = useState<ResponseTab>('response');
  const locale = i18n.language;
  const bodyText = formatBody(result);
  const headersText = result.headers.map(header => `${header.name}: ${header.value}`).join('\n');
  const contentType = headerValue(result.headers, 'content-type');
  const requestId = headerValue(result.headers, 'x-sharpai-request');
  const items = describeBody(result);
  const lines = bodyText.length === 0 ? 0 : bodyText.split('\n').length;

  const metadata: MetadataItem[] = [
    { key: 'time', label: t('apiExplorer.meta.time'), value: formatDurationMs(result.durationMs, locale), title: t('apiExplorer.meta.timeHelp', { firstByte: formatDurationMs(result.firstByteMs, locale) }) },
    { key: 'size', label: t('apiExplorer.meta.size'), value: formatBytes(result.sizeBytes, locale), title: t('apiExplorer.meta.sizeHelp', { bytes: formatNumber(result.sizeBytes, locale) }) },
    { key: 'type', label: t('apiExplorer.meta.type'), value: contentType ?? t('apiExplorer.meta.none') },
    ...(items !== undefined ? [{ key: 'items', label: t('apiExplorer.meta.items'), value: formatNumber(Number(items), locale) }] : []),
    ...(result.binary ? [] : [{ key: 'lines', label: t('apiExplorer.meta.lines'), value: formatNumber(lines, locale) }]),
    { key: 'headers', label: t('apiExplorer.meta.headers'), value: formatNumber(result.headers.length, locale) },
    { key: 'received', label: t('apiExplorer.meta.received'), value: formatDateTime(result.receivedAt, locale), title: result.receivedAt },
    ...(requestId ? [{ key: 'request', label: t('apiExplorer.meta.requestId'), value: requestId }] : []),
  ];

  const tabs: { id: ResponseTab; label: string; count?: number }[] = [
    { id: 'response', label: t('apiExplorer.responseTab') },
    { id: 'headers', label: t('apiExplorer.headersTab'), count: result.headers.length },
  ];
  const onTabKey = (event: KeyboardEvent<HTMLDivElement>): void => {
    if (!['ArrowLeft', 'ArrowRight', 'Home', 'End'].includes(event.key)) return;
    event.preventDefault();
    const current = tabs.findIndex(entry => entry.id === tab);
    const direction = (event.key === 'ArrowRight' ? 1 : -1) * (document.documentElement.dir === 'rtl' ? -1 : 1);
    const next = event.key === 'Home' ? 0 : event.key === 'End' ? tabs.length - 1 : (current + direction + tabs.length) % tabs.length;
    setTab(tabs[next].id);
    document.getElementById(`api-response-tab-${tabs[next].id}`)?.focus();
  };

  return <section className="sa-api-response" aria-label={t('apiExplorer.response')}>
    <div className="sa-api-response__meta">
      <StatusBadge tone={toneForHttpStatus(result.status)} dot>
        <span className="sa-api-response__status">{result.status}</span>
        {result.statusText ? <span className="sa-api-response__status-text">{result.statusText}</span> : null}
      </StatusBadge>
      <dl className="sa-api-response__facts">
        {metadata.map(item => <div key={item.key} className="sa-api-response__fact" title={item.title}>
          <dt>{item.label}</dt><dd>{item.value}</dd>
        </div>)}
      </dl>
    </div>
    <div className="sa-api-response__bar">
      <div className="sa-access-tabs sa-api-response__tabs" role="tablist" aria-label={t('apiExplorer.responseTabs')} onKeyDown={onTabKey}>
        {tabs.map(entry => <button key={entry.id} type="button" id={`api-response-tab-${entry.id}`} role="tab" aria-selected={tab === entry.id} aria-controls={`api-response-panel-${entry.id}`} tabIndex={tab === entry.id ? 0 : -1} className={`sa-access-tab ${tab === entry.id ? 'sa-access-tab--active' : ''}`} onClick={() => setTab(entry.id)}>
          {entry.label}{entry.count !== undefined ? <span className="sa-api-response__count">{formatNumber(entry.count, locale)}</span> : null}
        </button>)}
      </div>
      {tab === 'response' && result.binary ? null : <CopyButton key={tab} value={tab === 'response' ? bodyText : headersText} label={tab === 'response' ? t('apiExplorer.copyResponse') : t('apiExplorer.copyHeaders')} />}
    </div>
    <div id={`api-response-panel-${tab}`} role="tabpanel" aria-labelledby={`api-response-tab-${tab}`}>
      {tab === 'response'
        ? (result.binary
          ? <div className="sa-api-response__binary"><p>{t('apiExplorer.binaryBody', { size: formatBytes(result.sizeBytes, locale), type: contentType ?? t('apiExplorer.meta.none') })}</p>
              {result.blob && <button type="button" className="sa-btn" onClick={() => { if (result.blob) saveBlob(result.blob, result.filename ?? 'response.bin'); }}><Icon name="download" />{t('apiExplorer.downloadBody')}</button>}</div>
          : bodyText.length > 0 ? <pre className="sa-json">{bodyText}</pre> : <p className="sa-heading-description">{t('apiExplorer.emptyBody')}</p>)
        : (result.headers.length > 0
          ? <table className="sa-api-response__headers"><thead><tr><th scope="col">{t('apiExplorer.headerName')}</th><th scope="col">{t('apiExplorer.headerValue')}</th></tr></thead>
              <tbody>{result.headers.map(header => <tr key={header.name}><th scope="row"><code>{header.name}</code></th><td><code>{header.value}</code></td></tr>)}</tbody></table>
          : <p className="sa-heading-description">{t('apiExplorer.noHeaders')}</p>)}
    </div>
  </section>;
}
