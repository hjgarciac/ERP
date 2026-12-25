import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { ArrowDown, ArrowUp, ArrowUpDown, ChevronLeft, ChevronRight, Download, FileSpreadsheet, Search, X } from 'lucide-react';
import { useEffect, useId, useMemo, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button } from '../button';
import { ErrorState } from '../ErrorState';
import { Input, NativeSelect } from '../input';
import { toast } from '../toast-store';
import { ChoiceFilter } from './ChoiceFilter';
import { downloadCsv, toCsv } from './csv';
import { DATE_PRESETS, presetRange, rangeKeys } from './dates';
import type { CursorPage, DataTableColumn, DataTableQuery, SortState } from './types';
import { useDebouncedValue } from './useDebouncedValue';
import { api, idempotencyHeaders, unwrap } from '@/shared/api/client';
import { notifyError } from '@/shared/api/queryClient';
import { useIdempotentMutation } from '@/shared/api/useIdempotentMutation';
import { cn } from '@/shared/lib/cn';
import { useShortcut } from '@/shared/shortcuts/context';

const PAGE_SIZES = [10, 25, 50, 100] as const;
/** Máximo que admite la Api por página. */
const EXPORT_PAGE_SIZE = 200;

export interface DataTableProps<T> {
  /** Título accesible de la tabla (caption). */
  caption: string;
  columns: DataTableColumn<T>[];
  /** Prefijo de la clave de TanStack Query; se le añaden cursor, orden y filtros. */
  queryKey: readonly unknown[];
  fetchPage: (query: DataTableQuery, signal: AbortSignal) => Promise<CursorPage<T>>;
  getRowId: (row: T) => string;
  /** Cada cuántos milisegundos se vuelve a leer sola, para lo que cambia sin que el usuario haga nada. */
  refreshMs?: number;
  /**
   * Aún no se sabe con qué filtrar (p. ej. la sucursal activa, con `!useOrgReady()`): se ve cargando y no pide nada, en vez de
   * mostrar un momento la lista sin ese filtro y perder el clic de quien ya eligió una fila.
   */
  waiting?: boolean;
  /** Muestra la búsqueda general (filtro "q"). */
  searchable?: boolean;
  initialSort?: SortState | null;
  initialPageSize?: (typeof PAGE_SIZES)[number];
  /** Nombre del archivo CSV (sin extensión). Sin él no se ofrece exportar. */
  exportFileName?: string;
  /** Máximo de filas a exportar (se recorren las páginas con el mismo orden y filtros). */
  maxExportRows?: number;
  /**
   * Exportación completa en el servidor, como trabajo asíncrono y sin límite de filas (ADR-0021): la lista y cómo pasar los
   * filtros de la tabla a sus parámetros. El archivo queda en "Importar y exportar".
   */
  serverExport?: ServerExport;
  /** Enlaza los atajos "/", "[" y "]" (desactivar si hay varias tablas en pantalla). */
  enableShortcuts?: boolean;
  /** Filtros con los que abre (por ejemplo, los de la dirección de la página). */
  initialFilters?: Record<string, string>;
  /** Cada vez que cambian los filtros activos (ya sin espacios ni vacíos): para guardarlos en la dirección de la página. */
  onFiltersChange?: (filters: Record<string, string>) => void;
  /**
   * Al hacer clic en una fila (fuera de sus botones y enlaces). Es un atajo del ratón: la fila debe tener también un botón
   * que haga lo mismo, para el teclado y los lectores de pantalla.
   */
  onRowClick?: (row: T) => void;
}

export interface ServerExport {
  list: string;
  parameters: (filters: Record<string, string>) => Record<string, string>;
}

/** Pide la exportación al servidor; el worker la genera aunque se cierre la pantalla. */
function useServerExport() {
  const { t } = useTranslation();
  return useIdempotentMutation({
    mutationFn: (body: { list: string; format: 'xlsx' | 'csv'; parameters: Record<string, string> }, key: string) =>
      unwrap(api.POST('/api/v1/exports', { headers: idempotencyHeaders(key), body })),
    onSuccess: () => toast({ variant: 'success', title: t('table.exportQueued'), description: t('table.exportQueuedHelp') }),
  });
}

function nextSort(current: SortState | null, columnId: string): SortState | null {
  if (current?.columnId !== columnId) return { columnId, direction: 'asc' };
  return current.direction === 'asc' ? { columnId, direction: 'desc' } : null;
}

function activeFilters(filters: Record<string, string>): Record<string, string> {
  return Object.fromEntries(Object.entries(filters).filter(([, v]) => v.trim() !== '').map(([k, v]) => [k, v.trim()]));
}

/**
 * Tabla de datos con paginación por cursor (anterior/siguiente con pila de cursores), orden por columna, filtros
 * (búsqueda general, texto y lista por columna) y exportación CSV de todas las páginas.
 */
export function DataTable<T>({
  caption,
  columns,
  queryKey,
  fetchPage,
  getRowId,
  refreshMs,
  waiting = false,
  searchable = true,
  initialSort = null,
  initialPageSize = 25,
  exportFileName,
  maxExportRows = 10_000,
  serverExport,
  enableShortcuts = true,
  initialFilters,
  onFiltersChange,
  onRowClick,
}: DataTableProps<T>) {
  const { t, i18n } = useTranslation();
  const id = useId();
  const searchRef = useRef<HTMLInputElement>(null);
  const [sort, setSort] = useState<SortState | null>(initialSort);
  const [pageSize, setPageSize] = useState<number>(initialPageSize);
  const [rawFilters, setRawFilters] = useState<Record<string, string>>(() => initialFilters ?? {});
  // Pila de cursores: cursors[i] abre la página i (la primera es null).
  const [cursors, setCursors] = useState<(string | null)[]>([null]);
  const [exporting, setExporting] = useState(false);
  const exportAll = useServerExport();

  const filters = useDebouncedValue(useMemo(() => activeFilters(rawFilters), [rawFilters]), 300);
  const pageIndex = cursors.length - 1;
  const changed = useRef(onFiltersChange);
  // La última versión del aviso, sin volver a avisar solo porque el padre pasó otra función.
  useEffect(() => {
    changed.current = onFiltersChange;
  });
  useEffect(() => changed.current?.(filters), [filters]);
  const query: DataTableQuery = { cursor: cursors[pageIndex] ?? null, limit: pageSize, sort, filters };

  const result = useQuery({
    queryKey: [...queryKey, query],
    queryFn: ({ signal }) => fetchPage(query, signal),
    placeholderData: keepPreviousData,
    enabled: !waiting,
    // Si falla, espera a que el usuario reintente en vez de repetir el error.
    refetchInterval: (q) => (refreshMs === undefined || q.state.status === 'error' ? false : refreshMs),
  });

  const page = result.data;
  const hasNext = Boolean(page?.nextCursor);
  const hasPrevious = pageIndex > 0;
  const resetPaging = () => setCursors([null]);

  const goNext = () => {
    if (page?.nextCursor && !result.isPlaceholderData) setCursors((c) => [...c, page.nextCursor]);
  };
  const goPrevious = () => setCursors((c) => (c.length > 1 ? c.slice(0, -1) : c));

  useShortcut('table.search', () => searchRef.current?.focus(), enableShortcuts && searchable);
  useShortcut('table.next', goNext, enableShortcuts);
  useShortcut('table.previous', goPrevious, enableShortcuts);

  const setFilter = (columnId: string, value: string) => setFilters({ [columnId]: value });
  const setFilters = (values: Record<string, string>) => {
    setRawFilters((f) => ({ ...f, ...values }));
    resetPaging();
  };
  const clearFilters = () => {
    setRawFilters({});
    resetPaging();
  };
  const anyFilter = Object.values(rawFilters).some((v) => v.trim() !== '');

  const exportCsv = async () => {
    if (!exportFileName) return;
    const exportable = columns.filter((c) => c.csv);
    setExporting(true);
    try {
      const rows: T[] = [];
      let cursor: string | null = null;
      const controller = new AbortController();
      do {
        const next: CursorPage<T> = await fetchPage(
          { cursor, limit: EXPORT_PAGE_SIZE, sort, filters },
          controller.signal,
        );
        rows.push(...next.items);
        cursor = next.nextCursor;
      } while (cursor && rows.length < maxExportRows);
      const truncated = rows.length > maxExportRows || cursor !== null;
      const content = toCsv(
        exportable.map((c) => c.header),
        rows.slice(0, maxExportRows).map((row) => exportable.map((c) => c.csv?.(row))),
        { locale: i18n.language },
      );
      downloadCsv(exportFileName, content);
      toast({
        variant: 'success',
        title: t('table.exported', { count: Math.min(rows.length, maxExportRows) }),
        ...(truncated ? { description: t('table.exportTruncated', { max: maxExportRows }) } : {}),
      });
    } catch (error) {
      notifyError(error);
    } finally {
      setExporting(false);
    }
  };

  const selectFilters = columns.filter((c) => c.filter?.type === 'select');
  const textFilters = columns.filter((c) => c.filter?.type === 'text');
  const dateFilters = columns.filter((c) => c.filter?.type === 'dateRange');
  const choiceFilters = columns.filter((c) => c.filter?.type === 'choice');
  const statusId = `${id}-status`;

  return (
    <div className="space-y-3">
      <div className="flex flex-wrap items-end gap-3" role="search" aria-label={t('table.filters')}>
        {searchable ? (
          <div className="relative w-full max-w-xs">
            <label htmlFor={`${id}-q`} className="sr-only">
              {t('table.search')}
            </label>
            <Search className="pointer-events-none absolute top-2.5 left-2.5 size-4 text-muted-foreground" aria-hidden />
            <Input
              ref={searchRef}
              id={`${id}-q`}
              type="search"
              className="pl-8"
              placeholder={t('table.searchPlaceholder')}
              value={rawFilters['q'] ?? ''}
              onChange={(e) => setFilter('q', e.target.value)}
            />
          </div>
        ) : null}
        {choiceFilters.map((column) =>
          column.filter?.type === 'choice' ? (
            <ChoiceFilter
              key={column.id}
              id={`${id}-f-${column.id}`}
              label={column.header}
              source={column.filter.source}
              value={rawFilters[column.id] ?? ''}
              onChange={(value) => setFilter(column.id, value)}
            />
          ) : null,
        )}
        {textFilters.map((column) => (
          <div key={column.id} className="w-44">
            <label htmlFor={`${id}-f-${column.id}`} className="mb-1 block text-xs text-muted-foreground">
              {column.header}
            </label>
            <Input
              id={`${id}-f-${column.id}`}
              value={rawFilters[column.id] ?? ''}
              placeholder={column.filter?.type === 'text' ? column.filter.placeholder : undefined}
              onChange={(e) => setFilter(column.id, e.target.value)}
            />
          </div>
        ))}
        {selectFilters.map((column) => (
          <div key={column.id} className="w-44">
            <label htmlFor={`${id}-f-${column.id}`} className="mb-1 block text-xs text-muted-foreground">
              {column.header}
            </label>
            <NativeSelect
              id={`${id}-f-${column.id}`}
              value={rawFilters[column.id] ?? ''}
              onChange={(e) => setFilter(column.id, e.target.value)}
            >
              <option value="">{t('table.all')}</option>
              {column.filter?.type === 'select'
                ? column.filter.options.map((o) => (
                    <option key={o.value} value={o.value}>
                      {o.label}
                    </option>
                  ))
                : null}
            </NativeSelect>
          </div>
        ))}
        {dateFilters.map((column) => {
          const keys = rangeKeys(column.id);
          const [from, to] = [rawFilters[keys.from] ?? '', rawFilters[keys.to] ?? ''];
          return (
            <fieldset key={column.id} className="flex flex-wrap items-end gap-2">
              <legend className="sr-only">{column.header}</legend>
              <div className="w-40">
                <label htmlFor={`${id}-f-${keys.from}`} className="mb-1 block text-xs text-muted-foreground">
                  {t('table.dateFrom', { column: column.header })}
                </label>
                <Input
                  id={`${id}-f-${keys.from}`}
                  type="date"
                  value={from}
                  max={to || undefined}
                  onChange={(e) => setFilter(keys.from, e.target.value)}
                />
              </div>
              <div className="w-40">
                <label htmlFor={`${id}-f-${keys.to}`} className="mb-1 block text-xs text-muted-foreground">
                  {t('table.dateTo', { column: column.header })}
                </label>
                <Input
                  id={`${id}-f-${keys.to}`}
                  type="date"
                  value={to}
                  min={from || undefined}
                  onChange={(e) => setFilter(keys.to, e.target.value)}
                />
              </div>
              <div className="flex gap-1" role="group" aria-label={t('table.datePresets', { column: column.header })}>
                {DATE_PRESETS.map((preset) => {
                  const range = presetRange(preset);
                  const active = from === range.from && to === range.to;
                  return (
                    <Button
                      key={preset}
                      variant={active ? 'outline' : 'ghost'}
                      size="sm"
                      aria-pressed={active}
                      onClick={() => setFilters({ [keys.from]: range.from, [keys.to]: range.to })}
                    >
                      {t(`table.preset.${preset}`)}
                    </Button>
                  );
                })}
              </div>
            </fieldset>
          );
        })}
        {anyFilter ? (
          <Button variant="ghost" onClick={clearFilters}>
            <X aria-hidden />
            {t('table.clearFilters')}
          </Button>
        ) : null}
        {serverExport ? (
          <div className="ml-auto flex gap-2">
            {(['xlsx', 'csv'] as const).map((format) => (
              <Button
                key={format}
                variant="outline"
                disabled={exportAll.isPending}
                onClick={() => exportAll.mutate({ list: serverExport.list, format, parameters: serverExport.parameters(filters) })}
              >
                <FileSpreadsheet aria-hidden />
                {t(format === 'xlsx' ? 'table.exportAllXlsx' : 'table.exportAllCsv')}
              </Button>
            ))}
          </div>
        ) : null}
        {exportFileName ? (
          <Button variant="outline" className={serverExport ? undefined : 'ml-auto'} onClick={() => void exportCsv()} disabled={exporting || waiting}>
            <Download aria-hidden />
            {exporting ? t('table.exporting') : t('table.exportCsv')}
          </Button>
        ) : null}
      </div>

      {result.isError && !page ? (
        <ErrorState error={result.error} onRetry={() => void result.refetch()} />
      ) : (
        <div className="overflow-x-auto rounded-lg border border-border">
          <table
            className="w-full border-collapse text-sm"
            aria-busy={waiting || result.isFetching}
            aria-describedby={statusId}
          >
            <caption className="sr-only">{caption}</caption>
            <thead className="bg-muted/60">
              <tr>
                {columns.map((column) => {
                  const sorted = sort?.columnId === column.id ? sort.direction : null;
                  const ariaSort = sorted === 'asc' ? 'ascending' : sorted === 'desc' ? 'descending' : undefined;
                  const SortIcon = sorted === 'asc' ? ArrowUp : sorted === 'desc' ? ArrowDown : ArrowUpDown;
                  return (
                    <th
                      key={column.id}
                      scope="col"
                      aria-sort={column.sortable ? (ariaSort ?? 'none') : undefined}
                      className={cn(
                        'h-10 px-3 text-left font-medium text-muted-foreground',
                        column.align === 'end' && 'text-right',
                        column.className,
                      )}
                    >
                      {column.sortable ? (
                        <button
                          type="button"
                          className={cn(
                            '-mx-1 inline-flex items-center gap-1 rounded px-1 py-0.5 hover:text-foreground',
                            column.align === 'end' && 'flex-row-reverse',
                          )}
                          onClick={() => {
                            setSort((s) => nextSort(s, column.id));
                            resetPaging();
                          }}
                        >
                          {column.header}
                          <SortIcon className="size-3.5" aria-hidden />
                        </button>
                      ) : (
                        column.header
                      )}
                    </th>
                  );
                })}
              </tr>
            </thead>
            <tbody className={cn(result.isPlaceholderData && 'opacity-60')}>
              {page === undefined
                ? Array.from({ length: Math.min(pageSize, 8) }, (_, i) => (
                    <tr key={i} className="border-t border-border">
                      {columns.map((c) => (
                        <td key={c.id} className="h-10 px-3">
                          <span className="block h-3 w-3/4 animate-pulse rounded bg-muted" />
                        </td>
                      ))}
                    </tr>
                  ))
                : page.items.map((row) => (
                    <tr
                      key={getRowId(row)}
                      className={cn('border-t border-border hover:bg-muted/40', onRowClick && 'cursor-pointer')}
                      onClick={
                        onRowClick
                          ? (e) => {
                              if (!(e.target as HTMLElement).closest('button, a, input, select, textarea')) onRowClick(row);
                            }
                          : undefined
                      }
                    >
                      {columns.map((column) => (
                        <td
                          key={column.id}
                          className={cn('h-10 px-3', column.align === 'end' && 'text-right tabular-nums', column.className)}
                        >
                          {column.cell(row)}
                        </td>
                      ))}
                    </tr>
                  ))}
              {page?.items.length === 0 ? (
                <tr>
                  <td colSpan={columns.length} className="h-24 px-3 text-center text-muted-foreground">
                    {Object.keys(filters).length ? t('table.noResultsFiltered') : t('table.empty')}
                  </td>
                </tr>
              ) : null}
            </tbody>
          </table>
        </div>
      )}

      <div className="flex flex-wrap items-center justify-between gap-3 text-sm">
        <div className="flex items-center gap-2">
          <label htmlFor={`${id}-size`} className="text-muted-foreground">
            {t('table.rowsPerPage')}
          </label>
          <NativeSelect
            id={`${id}-size`}
            className="w-20"
            value={pageSize}
            onChange={(e) => {
              setPageSize(Number(e.target.value));
              resetPaging();
            }}
          >
            {PAGE_SIZES.map((size) => (
              <option key={size} value={size}>
                {size}
              </option>
            ))}
          </NativeSelect>
        </div>
        <p id={statusId} className="text-muted-foreground" aria-live="polite">
          {page ? t('table.pageStatus', { page: pageIndex + 1, count: page.items.length }) : t('table.loading')}
        </p>
        <nav className="flex gap-2" aria-label={t('table.pagination')}>
          <Button variant="outline" size="sm" onClick={goPrevious} disabled={!hasPrevious}>
            <ChevronLeft aria-hidden />
            {t('table.previous')}
          </Button>
          <Button variant="outline" size="sm" onClick={goNext} disabled={!hasNext || result.isPlaceholderData}>
            {t('table.next')}
            <ChevronRight aria-hidden />
          </Button>
        </nav>
      </div>
    </div>
  );
}
