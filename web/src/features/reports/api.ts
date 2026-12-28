import { api, unwrap } from '@/shared/api/client';
import type { components } from '@/shared/api/schema.gen';
import type { CursorPage, DataTableQuery } from '@/shared/ui/data-table/types';

type Schemas = components['schemas'];

export type Dashboard = Schemas['DashboardResponse'];
export type SalesRow = Schemas['SalesReportRow'];
export type AgingRow = Schemas['AgingReportRow'];
export type ValuationRow = Schemas['StockValuationRow'];
export type MovementsRow = Schemas['StockMovementsRow'];
export type TurnoverRow = Schemas['StockTurnoverRow'];
export type ReplenishmentRow = Schemas['ReplenishmentReportRow'];
export type CommissionRow = Schemas['CommissionReportRow'];
export type CommissionMovementRow = Schemas['CommissionMovementReportRow'];
export type FiscalRow = Schemas['FiscalStatusCount'];

export const permissions = {
  dashboardRead: 'reports.dashboard.read',
  salesRead: 'reports.sales.read',
  commissionRead: 'reports.commission.read',
  receivableRead: 'reports.receivable.read',
  payableRead: 'reports.payable.read',
  inventoryRead: 'reports.inventory.read',
  fiscalRead: 'reports.fiscal.read',
} as const;

/** Lo que responde cada reporte, por el último segmento de su ruta. */
export interface Reports {
  sales: Schemas['ReportResponseOfSalesReportRowAndSalesReportTotals'];
  commissions: Schemas['ReportResponseOfCommissionReportRowAndCommissionReportTotals'];
  'commission-movements': Schemas['ReportResponseOfCommissionMovementReportRowAndCommissionMovementReportTotals'];
  'receivables-aging': Schemas['ReportResponseOfAgingReportRowAndAgingReportTotals'];
  'payables-aging': Schemas['ReportResponseOfAgingReportRowAndAgingReportTotals'];
  'stock-valuation': Schemas['ReportResponseOfStockValuationRowAndStockValuationTotals'];
  'stock-movements': Schemas['ReportResponseOfStockMovementsRowAndStockMovementsTotals'];
  turnover: Schemas['ReportResponseOfStockTurnoverRowAndStockTurnoverTotals'];
  replenishment: Schemas['ReplenishmentReportResponse'];
  'fiscal-documents': Schemas['FiscalStatusReportResponse'];
}

export type ReportId = keyof Reports;
export type RowOf<R extends ReportId> = Reports[R]['items'][number];
export type TotalsOf<R extends ReportId> = Reports[R] extends { totals: infer T } ? NonNullable<T> : null;

/** Los mismos nombres en la consulta y en la exportación. */
export type ReportFilter = Partial<
  Record<
    'branchId' | 'warehouseId' | 'from' | 'to' | 'asOf' | 'groupBy' | 'salespersonId' | 'customerId' | 'partyId' | 'kind' | 'order' | 'status',
    string
  >
>;

/** Cómo de completos están los datos: el servidor lo dice en cada página. */
export interface Freshness {
  /** Hasta cuándo llegan, si van retrasados. */
  dataAsOf: string | null;
  /** Aún se está resumiendo el histórico. */
  building: boolean;
}

export interface ReportPage<R extends ReportId> extends CursorPage<RowOf<R>>, Freshness {
  /** Los de todo el reporte; solo en la primera página. */
  totals: TotalsOf<R> | null;
}

export const reportsKey = ['reports'] as const;

export async function fetchReport<R extends ReportId>(
  report: R,
  companyId: string,
  filter: ReportFilter,
  { cursor, limit }: Pick<DataTableQuery, 'cursor' | 'limit'>,
  signal: AbortSignal,
): Promise<ReportPage<R>> {
  // Todos comparten la forma de la petición: se tipa con uno y se cambia el segmento.
  const found = (await unwrap(
    api.GET(`/api/v1/reports/${report}` as '/api/v1/reports/sales', {
      signal,
      params: { query: { companyId, ...filter, Limit: limit, ...(cursor ? { Cursor: cursor } : {}) } },
    }),
  )) as unknown as Partial<ReportPage<R>> & Pick<ReportPage<R>, 'items' | 'dataAsOf'>;
  return {
    items: found.items,
    dataAsOf: found.dataAsOf,
    building: found.building ?? false,
    totals: found.totals ?? null,
    nextCursor: found.nextCursor ?? null,
  };
}

export const fetchDashboard = (companyId: string, branchId: string, signal: AbortSignal): Promise<Dashboard> =>
  unwrap(api.GET('/api/v1/reports/dashboard', { signal, params: { query: { companyId, ...(branchId ? { branchId } : {}) } } }));
