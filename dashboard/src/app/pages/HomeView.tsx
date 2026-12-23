import { useCallback, useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router-dom';
import { Icon } from '../Icon';
import type { ActivityBucket } from '../../components/ui';
import { formatNumber } from '../../i18n/format';
import { useApi } from '../ApiProvider';



function countModels(value: unknown): number {
  const record = (value ?? {}) as Record<string, unknown>;
  const models = record.models ?? record.Models;
  return Array.isArray(models) ? models.length : 0;
}

/** Observability stack services published by the Docker compose deployment. */
const TELEMETRY_SERVICES: { name: string; port: number; path: string }[] = [
  { name: 'Grafana', port: 9400, path: '/dashboards/f/sharpai' },
  { name: 'Prometheus', port: 9090, path: '/graph' },
  { name: 'Tempo', port: 3200, path: '/ready' },
  { name: 'Loki', port: 3100, path: '/ready' },
];

interface HomeSummary {
  total: number;
  buckets: ActivityBucket[];
}

function readSummary(value: unknown): HomeSummary {
  const record = (value ?? {}) as Record<string, unknown>;
  const raw = (record.Buckets ?? record.buckets ?? []) as Record<string, unknown>[];
  const buckets: ActivityBucket[] = raw.map((b) => ({
    start: String(b.BucketStartUtc ?? b.bucketStartUtc ?? ''),
    end: String(b.BucketEndUtc ?? b.bucketEndUtc ?? ''),
    success: Number(b.SuccessCount ?? b.successCount ?? 0),
    failure: Number(b.FailureCount ?? b.failureCount ?? 0),
  }));
  return { total: Number(record.TotalCount ?? record.totalCount ?? 0), buckets };
}

/** Overview view — KPIs, request-activity chart, and a recent-failures panel with manual refresh. */
export function HomeView(): JSX.Element {
  const { t, i18n } = useTranslation();
  const api = useApi();
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState(false);
  const [onDisk, setOnDisk] = useState<number | null>(null);
  const [resident, setResident] = useState<number | null>(null);
  const [promptCount,setPromptCount]=useState<number|null>(null);
  const [configurationCount,setConfigurationCount]=useState<number|null>(null);
  const [summary, setSummary] = useState<HomeSummary | null>(null);


  const load = useCallback(async (): Promise<void> => {
    setLoading(true);
    const [tags, ps, sum, prompts, configurations] = await Promise.all([
      api.listModels().catch(() => null),
      api.runningModels().catch(() => null),
      api.requestHistorySummary().catch(() => null),
      api.libraryList('system-prompts',{pageSize:1}).catch(()=>null),
      api.libraryList('model-configurations',{pageSize:1}).catch(()=>null),
    ]);
    setError([tags, ps, sum, prompts, configurations].some(value => value === null));
    setLoading(false);
    setOnDisk(tags === null ? null : countModels(tags));
    setPromptCount(prompts?Number(prompts.TotalRecords):null);
    setConfigurationCount(configurations?Number(configurations.TotalRecords):null);
    setResident(ps === null ? null : countModels(ps));
    setSummary(sum === null ? null : readSummary(sum));
  }, [api]);

  useEffect(() => {
    void load();
  }, [load]);

  const baseUrl = typeof window !== 'undefined' ? window.location.origin : '';
  const show = (value: number | null): string => (value === null ? '—' : formatNumber(value, i18n.language));

  return (
    <div>
      <div className="sa-page__toolbar">
        <div><h1 className="sa-page__title">{t('home.title')}</h1><p className="sa-heading-description">{t('text.yourModelsRequestActivityAndServerHealth')}</p></div>
        <button type="button" className="sa-btn--icon sa-btn" disabled={loading} onClick={() => void load()} aria-label={t('home.refresh')}><Icon name="refresh"/></button>
      </div>

      {error && <div className="sa-settings-note" role="alert">{t('text.someServerDataCouldNotBeLoaded')}</div>}
      <div className="sa-kpis sa-home-kpis">{[
  {label:'home.modelsOnDisk',icon:'/models',value:show(onDisk),color:'violet'},
  {label:'home.residentModels',icon:'/playground',value:show(resident),color:'green'},
  {label:'home.requests',icon:'/request-history',value:show(summary?.total??null),color:'blue'},
  {label:'library.promptsTitle',icon:'/system-prompts',value:show(promptCount),color:'amber'},
  {label:'library.configurationsTitle',icon:'/model-configurations',value:show(configurationCount),color:'cyan'},
].map(({label,icon,value,color})=><div className={`sa-kpi sa-kpi--${color}`} key={label}><div className="sa-kpi__label"><Icon name={icon}/>{t(label)}</div><div className="sa-kpi__value">{value}</div></div>)}</div>

      <div className="sa-quick-actions">{[
  {path:'/system-prompts',label:'library.managePrompts',help:'library.promptsHelp'},
  {path:'/model-configurations',label:'library.manageConfigurations',help:'library.configurationsHelp'},
  {path:'/models',label:'quick.models',help:'quick.modelsHelp'},
  {path:'/playground',label:'quick.test',help:'quick.testHelp'},
  {path:'/api-explorer',label:'quick.api',help:'quick.apiHelp'},
  {path:'/files',label:'quick.files',help:'quick.filesHelp'},
].map(({path,label,help})=><Link className="sa-quick-card" to={path} key={path}><Icon name={path}/><strong>{t(label)}</strong><p>{t(help)}</p></Link>)}</div>

      <section className="sa-telemetry-card" aria-labelledby="sa-telemetry-title">
        <div className="sa-telemetry-card__text"><Icon name="/observability"/><div><h2 id="sa-telemetry-title">{t('observability.endpoints')}</h2><p>{t('observability.prometheusText', { url: `${baseUrl}/metrics` })}</p></div></div>
        <div className="sa-observability-links">
          {TELEMETRY_SERVICES.map(service =>
            <a key={service.name} className="sa-btn" href={`${window.location.protocol}//${window.location.hostname}:${service.port}${service.path}`} target="_blank" rel="noreferrer">{t('observability.openService', { service: service.name })}</a>
          )}
        </div>
      </section>
    </div>
  );
}
