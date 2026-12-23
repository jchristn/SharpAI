import { useEffect, useRef, useState } from 'react';
import type { ReactNode } from 'react';
import { createPortal } from 'react-dom';
import { useTranslation } from 'react-i18next';
import './ui.css';

export interface ColumnChoice {
  key: string;
  label: ReactNode;
  /** Required columns are always shown and cannot be unchecked. */
  required: boolean;
}

export interface ColumnsControlProps {
  columns: ColumnChoice[];
  visible: string[];
  onChange: (visible: string[]) => void;
  onReset: () => void;
}

/**
 * The pagination-bar "Columns" control: a portaled checklist that chooses which table columns render.
 * Required columns stay checked and disabled so a table can never lose its identifying or action column.
 */
export function ColumnsControl({ columns, visible, onChange, onReset }: ColumnsControlProps): JSX.Element {
  const { t } = useTranslation();
  const trigger = useRef<HTMLButtonElement>(null);
  const panel = useRef<HTMLDivElement>(null);
  const [open, setOpen] = useState(false);
  const [coords, setCoords] = useState<{ top: number; left: number }>({ top: 0, left: 0 });

  useEffect(() => {
    if (!open) return;
    const place = (): void => {
      const rect = trigger.current?.getBoundingClientRect();
      if (!rect) return;
      const width = panel.current?.offsetWidth ?? 220;
      const height = panel.current?.offsetHeight ?? 0;
      const below = rect.bottom + 4;
      const top = below + height > window.innerHeight - 8 ? Math.max(8, rect.top - height - 4) : below;
      setCoords({ top, left: Math.max(8, Math.min(rect.right - width, window.innerWidth - width - 8)) });
    };
    const onKey = (event: KeyboardEvent): void => { if (event.key === 'Escape') { setOpen(false); trigger.current?.focus(); } };
    const onDown = (event: MouseEvent): void => {
      const target = event.target as Node;
      if (!trigger.current?.contains(target) && !panel.current?.contains(target)) setOpen(false);
    };
    place();
    panel.current?.querySelector<HTMLInputElement>('input:not(:disabled)')?.focus({ preventScroll: true });
    window.addEventListener('scroll', place, true);
    window.addEventListener('resize', place);
    window.addEventListener('keydown', onKey);
    document.addEventListener('mousedown', onDown);
    return () => {
      window.removeEventListener('scroll', place, true);
      window.removeEventListener('resize', place);
      window.removeEventListener('keydown', onKey);
      document.removeEventListener('mousedown', onDown);
    };
  }, [open]);

  const toggle = (key: string, checked: boolean): void => {
    const next = checked ? [...visible, key] : visible.filter(item => item !== key);
    onChange(columns.map(column => column.key).filter(item => next.includes(item)));
  };

  const shown = columns.filter(column => visible.includes(column.key)).length;

  return <>
    <button ref={trigger} type="button" className="sa-btn sa-btn--sm sa-columns-trigger" aria-haspopup="dialog" aria-expanded={open} onClick={() => setOpen(value => !value)} title={t('table.columnsHelp')}>
      <svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true"><rect x="3" y="4" width="18" height="16" rx="2"/><path d="M9 4v16M15 4v16"/></svg>
      {t('table.columns')}<span className="sa-columns-trigger__count">{shown}/{columns.length}</span>
    </button>
    {open ? createPortal(
      <div ref={panel} className="sa-columns-panel" role="dialog" aria-label={t('table.columnsTitle')} style={{ top: coords.top, left: coords.left }}>
        <div className="sa-columns-panel__header"><strong>{t('table.columnsTitle')}</strong><button type="button" className="sa-btn sa-btn--ghost sa-btn--sm" onClick={onReset}>{t('table.resetColumns')}</button></div>
        <ul>{columns.map(column => <li key={column.key}><label className={column.required ? 'sa-columns-panel__required' : undefined}>
          <input type="checkbox" checked={column.required || visible.includes(column.key)} disabled={column.required} onChange={event => toggle(column.key, event.target.checked)} />
          <span>{column.label}</span>
        </label></li>)}</ul>
      </div>, document.body) : null}
  </>;
}
