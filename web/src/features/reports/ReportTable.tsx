import { useCallback, useMemo, useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { fetchReport, reportsKey, type ReportFilter, type ReportId, type ReportPage, type RowOf, type TotalsOf } from './api';
import { useActiveOrg, useOrgReady } from '@/shared/layout/org';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { DataTable } from '@/shared/ui/data-table/DataTable';
import type { DataTableColumn, DataTableQuery } from '@/shared/ui/data-table/types';
import { FreshnessNotice } from '@/shared/ui/FreshnessNotice';
import { PageHeader } from '@/shared/ui/misc';

export interface ReportTotal {
  label: string;
  value: string;
}

export interface ReportTableProps<R extends ReportId> {
  report: R;
  filter: ReportFilter;
  columns: DataTableColumn<RowOf<R>>[];
  getRowId: (row: RowOf<R>) => string;
  /** Lo que se destaca encima de la tabla, de todo el reporte. */
  totals?: (totals: TotalsOf<R>) => ReportTotal[];
}

/** Título, filtros y tabla: la forma de todos los reportes. */
export function ReportScreen({ report, filters, children }: { report: ReportId; filters: ReactNode; children: ReactNode }) {
  const { t } = useTranslation('reports');
  const companyId = useActiveOrg()?.company.id;
  const orgReady = useOrgReady();
  const title = t(`${report}.title`);
  usePageTitle(title);
  return (
    <>
      <PageHeader title={title} description={t(`${report}.description`)} />
      {orgReady && !companyId ? (
        <p className="text-sm text-muted-foreground">{t('noCompany')}</p>
      ) : (
        <>
          {filters}
          {children}
        </>
      )}
    </>
  );
}

/** Tabla de un reporte con sus totales, el aviso de datos atrasados y la exportación completa en el servidor. */
export function ReportTable<R extends ReportId>({ filter, ...props }: ReportTableProps<R>) {
  const companyId = useActiveOrg()?.company.id;
  // Lo vacío no se envía: el servidor pone su valor por defecto.
  const active = Object.fromEntries(Object.entries(filter).filter(([, value]) => value));
  // Otro filtro empieza por su primera página y con otros totales.
  return <FilteredTable key={JSON.stringify([companyId, active])} companyId={companyId} filter={active} {...props} />;
}

function FilteredTable<R extends ReportId>({
  report,
  filter: given,
  companyId,
  columns,
  getRowId,
  totals,
}: ReportTableProps<R> & { companyId: string | undefined }) {
  const { t } = useTranslation('reports');
  // Sin el genérico: las claves de traducción se comprueban contra todos los reportes.
  const id: ReportId = report;
  const [filter] = useState(given);
  const [loaded, setLoaded] = useState<Pick<ReportPage<R>, 'dataAsOf' | 'building' | 'totals'> | null>(null);
  const fetchPage = useCallback(
    (query: DataTableQuery, signal: AbortSignal) => fetchReport(report, companyId!, filter, query, signal),
    [report, companyId, filter],
  );
  const onPage = useCallback(
    (page: ReportPage<R>) =>
      setLoaded((before) => ({ dataAsOf: page.dataAsOf, building: page.building, totals: page.totals ?? before?.totals ?? null })),
    [],
  );
  const serverExport = useMemo(
    () => ({ list: `reports.${report.replaceAll('-', '_')}`, parameters: () => ({ companyId: companyId!, ...filter }) }),
    [report, companyId, filter],
  );
  const summary = loaded?.totals && totals ? totals(loaded.totals) : [];
  return (
    <>
      <FreshnessNotice dataAsOf={loaded?.dataAsOf} building={loaded?.building ?? false} />
      {summary.length > 0 ? (
        <dl aria-label={t('totals')} className="mb-4 flex flex-wrap gap-x-8 gap-y-3">
          {summary.map((total) => (
            <div key={total.label}>
              <dt className="text-xs text-muted-foreground">{total.label}</dt>
              <dd className="text-lg font-semibold">{total.value}</dd>
            </div>
          ))}
        </dl>
      ) : null}
      <DataTable<RowOf<R>, ReportPage<R>>
        caption={t(`${id}.title`)}
        waiting={!companyId}
        columns={columns}
        queryKey={[...reportsKey, report, companyId ?? null, filter]}
        fetchPage={fetchPage}
        onPage={onPage}
        getRowId={getRowId}
        searchable={false}
        initialPageSize={50}
        exportFileName={t(`${id}.exportFileName`)}
        {...(companyId ? { serverExport } : {})}
      />
    </>
  );
}
