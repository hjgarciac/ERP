import { useId, useMemo } from 'react';
import { useTranslation } from 'react-i18next';
import type { ReportFilter, SalesRow } from './api';
import { useReportColumns } from './columns';
import { BranchFilter, FilterBar, PeriodFilter, SelectFilter } from './filters';
import { ReportScreen, ReportTable } from './ReportTable';
import { useReportFilter } from './useReportFilter';
import { useUnitName } from '@/features/catalog/api';
import { partySource, permissions as partiesPermissions } from '@/features/parties/api';
import { usePermissions } from '@/shared/auth/me';
import { useFormat } from '@/shared/i18n/useFormat';
import { ChoiceFilter } from '@/shared/ui/data-table/ChoiceFilter';
import type { DataTableColumn } from '@/shared/ui/data-table/types';

const groupings = ['day', 'month', 'salesperson', 'customer', 'product'] as const;
type Grouping = (typeof groupings)[number];
const customers = partySource('customer');
const salespeople = partySource('salesperson');

/** Ventas menos notas crédito, por periodo, vendedor, cliente o producto. */
export function SalesReportPage() {
  const { t } = useTranslation('reports');
  const id = useId();
  const canChooseParty = usePermissions()(partiesPermissions.read);
  const [filter, change] = useReportFilter('month');
  const groupBy = (filter.groupBy ?? 'day') as Grouping;
  const byProduct = groupBy === 'product';
  // Las ventas por producto no se guardan por cliente ni vendedor: ese filtro no aplica.
  const sent: ReportFilter = byProduct ? { ...filter, customerId: '', salespersonId: '' } : filter;
  return (
    <ReportScreen
      report="sales"
      filters={
        <FilterBar>
          <SelectFilter
            label={t('filters.groupBy')}
            value={groupBy}
            options={groupings.map((g) => ({ value: g, label: t(`sales.groupBy.${g}`) }))}
            onChange={(value) => change({ groupBy: value })}
          />
          <BranchFilter filter={filter} onChange={change} />
          {canChooseParty && !byProduct ? (
            <>
              <ChoiceFilter id={`${id}-c`} label={t('filters.customer')} source={customers} value={filter.customerId ?? ''} onChange={(customerId) => change({ customerId })} />
              <ChoiceFilter id={`${id}-s`} label={t('filters.salesperson')} source={salespeople} value={filter.salespersonId ?? ''} onChange={(salespersonId) => change({ salespersonId })} />
            </>
          ) : null}
          <PeriodFilter filter={filter} onChange={change} />
        </FilterBar>
      }
    >
      <SalesTable filter={sent} groupBy={groupBy} />
    </ReportScreen>
  );
}

function SalesTable({ filter, groupBy }: { filter: ReportFilter; groupBy: Grouping }) {
  const { t } = useTranslation('reports');
  const format = useFormat();
  const unitName = useUnitName();
  const { money, moneyColumn, quantityColumn, text, code } = useReportColumns();
  const columns = useMemo<DataTableColumn<SalesRow>[]>(() => {
    const amounts = [moneyColumn<SalesRow>('net', (r) => r.net), moneyColumn<SalesRow>('tax', (r) => r.tax), moneyColumn<SalesRow>('total', (r) => r.total, true)];
    const documents = quantityColumn<SalesRow>('documents', (r) => r.documents);
    if (groupBy === 'day' || groupBy === 'month') {
      const show = (period: string | null) =>
        !period ? '—' : groupBy === 'day' ? format.date(period) : format.date(`${period}-01`, { year: 'numeric', month: 'long' });
      return [{ ...text<SalesRow>('period', (r) => r.period), cell: (r) => show(r.period) }, documents, ...amounts];
    }
    const unnamed = (r: SalesRow) => r.name ?? t(r.id ? 'unknown' : `sales.none.${groupBy}`);
    return groupBy === 'product'
      ? [
          code('sku', (r) => r.code),
          text('product', unnamed),
          quantityColumn('quantity', (r) => r.quantity),
          text('unit', (r) => (r.unit ? unitName(r.unit) : null)),
          moneyColumn('discount', (r) => r.discount),
          ...amounts,
        ]
      : [code('identification', (r) => r.code), text(groupBy, unnamed), documents, ...amounts];
  }, [groupBy, format, unitName, t, moneyColumn, quantityColumn, text, code]);
  return (
    <ReportTable
      report="sales"
      filter={filter}
      columns={columns}
      getRowId={(r) => r.period ?? r.id ?? 'none'}
      totals={(s) => [
        { label: t('columns.total'), value: money(s.total) },
        { label: t('columns.net'), value: money(s.net) },
        { label: t('columns.tax'), value: money(s.tax) },
        ...(s.documents == null ? [] : [{ label: t('columns.documents'), value: format.number(s.documents) }]),
      ]}
    />
  );
}
