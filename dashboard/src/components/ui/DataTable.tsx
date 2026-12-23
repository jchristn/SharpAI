import { useTranslation } from 'react-i18next';
import { useState } from 'react';
import type { ReactNode } from 'react';
import { formatNumber } from '../../i18n/format';
import { ColumnsControl } from './ColumnsControl';
import { Pagination } from './Pagination';
import './ui.css';

export type SortDirection = 'asc' | 'desc';

export interface Column<T> {
  key: string;
  header: ReactNode;
  render?: (row: T) => ReactNode;
  /** Accessor used when no render is provided. */
  accessor?: (row: T) => ReactNode;
  sortable?: boolean;
  help?: string;
  width?: string;
  /** Always shown; the Columns control cannot hide it. The actions column is always required. */
  required?: boolean;
  /** Hidden until the user turns it on from the Columns control. */
  defaultHidden?: boolean;
  /** Plain-text name for the Columns control when the header is empty or not a string. */
  label?: string;
}

export interface DataTableProps<T> {
  columns: Column<T>[];
  rows: T[];
  rowKey: (row: T) => string;
  /** Storage key for the user's column choices; defaults to the page path plus the column keys. */
  tableId?: string;
  onRowClick?: (row:T)=>void;
  loading?: boolean;
  error?: string | null;
  emptyMessage?: string;
  sortColumn?: string;
  sortDirection?: SortDirection;
  onSort?: (columnKey: string, direction: SortDirection) => void;
  pagination?: {
    pageNumber: number;
    pageSize: number;
    totalRecords: number;
    onPageChange: (pageNumber: number) => void;
    onPageSizeChange: (pageSize: number) => void;
  };
}

/**
 * A generic data table with explicit loading/error/empty states, sortable headers (delegated to the
 * caller so sorting can be backend-driven), and above-the-table pagination. Wide content scrolls inside
 * its own container so the page body never scrolls horizontally.
 */
export function DataTable<T>(props: DataTableProps<T>): JSX.Element {
  const { t, i18n } = useTranslation();
  const { onRowClick, columns: allColumns, rows, rowKey, loading, error, emptyMessage, sortColumn, sortDirection, onSort, pagination } = props;
  const keys = allColumns.map(column => column.key);
  const storageKey = `sharpai.columns.${props.tableId ?? `${typeof window === 'undefined' ? '' : window.location.pathname}:${keys.join(',')}`}`;
  const isRequired = (column: Column<T>, index: number): boolean => column.required === true || column.key === 'actions' || (index === 0 && !allColumns.some(item => item.required));
  const defaults = allColumns.filter((column, index) => isRequired(column, index) || !column.defaultHidden).map(column => column.key);
  const [choice, setChoice] = useState<{ storageKey: string; visible: string[] | null }>(() => ({ storageKey, visible: readColumns(storageKey, keys) }));
  const stored = choice.storageKey === storageKey ? choice.visible : readColumns(storageKey, keys);
  const chosen = stored ?? defaults;
  const visible = allColumns.filter((column, index) => isRequired(column, index) || chosen.includes(column.key)).map(column => column.key);
  const columns = allColumns.filter(column => visible.includes(column.key));
  const save = (next: string[] | null): void => {
    setChoice({ storageKey, visible: next });
    try {
      if (next === null) localStorage.removeItem(storageKey);
      else localStorage.setItem(storageKey, JSON.stringify({ known: keys, visible: next }));
    } catch { /* storage is optional */ }
  };
  const nameOf = (column: Column<T>): ReactNode => column.label ?? (column.header || (column.key === 'actions' ? t('common.actions') : column.key));
  const columnsControl = allColumns.length > 1 ? <ColumnsControl
    columns={allColumns.map((column, index) => ({ key: column.key, label: nameOf(column), required: isRequired(column, index) }))}
    visible={visible}
    onChange={save}
    onReset={() => save(null)}
  /> : null;

  const headerClick = (column: Column<T>): void => {
    if (!column.sortable || !onSort) return;
    const nextDirection: SortDirection = sortColumn === column.key && sortDirection === 'asc' ? 'desc' : 'asc';
    onSort(column.key, nextDirection);
  };

  const sortIndicator = (column: Column<T>): string => {
    if (sortColumn !== column.key) return '';
    return sortDirection === 'asc' ? ' ▲' : ' ▼';
  };

  return (
    <div>
      {pagination
        ? <Pagination {...pagination}>{columnsControl}</Pagination>
        : <div className="sa-pagination"><span>{loading ? '' : t('pagination.range', { first: formatNumber(rows.length ? 1 : 0, i18n.language), last: formatNumber(rows.length, i18n.language), total: formatNumber(rows.length, i18n.language) })}</span><div className="sa-pagination__controls">{columnsControl}</div></div>}
      <div className="sa-table__wrap" tabIndex={0} role="region" aria-label={t('text.dataTable')}>
        <table className="sa-table">
          <thead>
            <tr>
              {columns.map((column) => (
                <th
                  key={column.key}
                  data-column-key={column.key}
                  title={column.help}
                  aria-label={typeof column.header === 'string' ? column.header || (column.key==='actions' ? t('common.actions') : undefined) : undefined}
                  className={column.sortable ? 'sa-sortable' : undefined}
                  style={column.width ? { width: column.width } : undefined}
                  onClick={() => headerClick(column)}
                  aria-sort={
                    sortColumn === column.key ? (sortDirection === 'asc' ? 'ascending' : 'descending') : undefined
                  }
                >
                  {column.header || (column.key === 'actions' ? t('common.actions') : '')}
                  {sortIndicator(column)}
                </th>
              ))}
            </tr>
          </thead>
          <tbody>
            {loading ? (
              <tr>
                <td className="sa-table__state" colSpan={columns.length}>
                  {t('text.loading')}</td>
              </tr>
            ) : error ? (
              <tr>
                <td className="sa-table__state" colSpan={columns.length}>
                  {error}
                </td>
              </tr>
            ) : rows.length === 0 ? (
              <tr>
                <td className="sa-table__state" colSpan={columns.length}>
                  {emptyMessage ?? t('common.none')}
                </td>
              </tr>
            ) : (
              rows.map((row) => (
                <tr key={rowKey(row)} className={onRowClick ? 'sa-table-row--interactive' : undefined} onClick={onRowClick ? event=>{const target=event.target as HTMLElement;if(target.closest('button,a,input,select,textarea,[role=menuitem],[role=button]'))return;onRowClick(row);} : undefined} onKeyDown={onRowClick ? event=>{if(event.target===event.currentTarget && (event.key==='Enter'||event.key===' ')){event.preventDefault();onRowClick(row);}} : undefined} tabIndex={onRowClick ? 0 : undefined}>
                  {columns.map((column) => (
                    <td key={column.key}>
                      {column.render ? column.render(row) : column.accessor ? column.accessor(row) : null}
                    </td>
                  ))}
                </tr>
              ))
            )}
          </tbody>
        </table>
      </div>
    </div>
  );
}

/** Reads a saved column choice; columns added since it was saved fall back to their defaults by returning null. */
function readColumns(storageKey: string, keys: string[]): string[] | null {
  try {
    const raw = localStorage.getItem(storageKey);
    if (!raw) return null;
    const parsed = JSON.parse(raw) as { known?: string[]; visible?: string[] };
    if (!Array.isArray(parsed.visible) || !Array.isArray(parsed.known)) return null;
    const known = parsed.known;
    const added = keys.filter(key => !known.includes(key));
    return added.length ? null : parsed.visible.filter(key => keys.includes(key));
  } catch { return null; }
}
