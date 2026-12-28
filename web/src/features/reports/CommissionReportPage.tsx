import { useId, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import type { CommissionMovementRow, CommissionRow, ReportFilter } from './api';
import { useReportColumns } from './columns';
import { BranchFilter, FilterBar, PeriodFilter, SelectFilter } from './filters';
import { ReportScreen, ReportTable } from './ReportTable';
import { useReportFilter } from './useReportFilter';
import { partySource, permissions as partiesPermissions } from '@/features/parties/api';
import { usePermissions } from '@/shared/auth/me';
import { useFormat } from '@/shared/i18n/useFormat';
import { Button } from '@/shared/ui/button';
import { ChoiceFilter } from '@/shared/ui/data-table/ChoiceFilter';
import type { DataTableColumn } from '@/shared/ui/data-table/types';

const views = ['commissions', 'commission-movements'] as const;
type View = (typeof views)[number];
const salespeople = partySource('salesperson');

/** Comisión ganada, restada y neta de cada vendedor, y los documentos de donde sale (ADR-0037). */
export function CommissionReportPage() {
  const { t } = useTranslation('reports');
  const id = useId();
  const canChooseParty = usePermissions()(partiesPermissions.read);
  const [view, setView] = useState<View>('commissions');
  const [filter, change] = useReportFilter('month');
  // Quien no consulta terceros no tiene el filtro para quitar el vendedor: se quita al volver al resumen.
  const show = (next: View) => {
    setView(next);
    if (next === 'commissions') change({ salespersonId: '' });
  };
  return (
    <ReportScreen
      report={view}
      filters={
        <FilterBar>
          <SelectFilter
            label={t('commissions.view')}
            value={view}
            options={views.map((v) => ({ value: v, label: t(`commissions.views.${v}`) }))}
            onChange={(value) => show(value as View)}
          />
          <BranchFilter filter={filter} onChange={change} />
          {canChooseParty ? (
            <ChoiceFilter id={`${id}-s`} label={t('filters.salesperson')} source={salespeople} value={filter.salespersonId ?? ''} onChange={(salespersonId) => change({ salespersonId })} />
          ) : null}
          <PeriodFilter filter={filter} onChange={change} />
        </FilterBar>
      }
    >
      {view === 'commissions' ? (
        <BySalesperson
          filter={filter}
          onDetail={(salespersonId) => {
            change({ salespersonId });
            setView('commission-movements');
          }}
        />
      ) : (
        <Movements filter={filter} />
      )}
    </ReportScreen>
  );
}

function BySalesperson({ filter, onDetail }: { filter: ReportFilter; onDetail: (salespersonId: string) => void }) {
  const { t } = useTranslation('reports');
  const format = useFormat();
  const { money, moneyColumn, code } = useReportColumns();
  const columns = useMemo<DataTableColumn<CommissionRow>[]>(() => {
    const name = (r: CommissionRow) => r.name ?? t('unknown');
    return [
      code('identification', (r) => r.identification),
      {
        id: 'salesperson',
        header: t('columns.salesperson'),
        cell: (r) => (
          <Button variant="link" size="sm" className="h-auto p-0" aria-label={t('commissions.detailOf', { name: name(r) })} onClick={() => onDetail(r.salespersonId)}>
            {name(r)}
          </Button>
        ),
        csv: name,
      },
      moneyColumn('netSales', (r) => r.sales),
      moneyColumn('earned', (r) => r.earned),
      moneyColumn('subtracted', (r) => r.subtracted),
      moneyColumn('commission', (r) => r.net, true),
    ];
  }, [t, moneyColumn, code, onDetail]);
  return (
    <ReportTable
      report="commissions"
      filter={filter}
      columns={columns}
      getRowId={(r) => r.salespersonId}
      totals={(s) => [
        { label: t('columns.commission'), value: money(s.net) },
        { label: t('columns.earned'), value: money(s.earned) },
        { label: t('columns.subtracted'), value: money(s.subtracted) },
        { label: t('columns.netSales'), value: money(s.sales) },
        { label: t('commissions.salespeople'), value: format.number(s.salespeople) },
      ]}
    />
  );
}

function Movements({ filter }: { filter: ReportFilter }) {
  const { t } = useTranslation('reports');
  const format = useFormat();
  const { money, moneyColumn, text, code } = useReportColumns();
  const columns = useMemo<DataTableColumn<CommissionMovementRow>[]>(() => {
    const document = (r: CommissionMovementRow) => {
      const type = t(`commissions.documentTypes.${r.documentType.replace('sales.', '')}`, { defaultValue: r.documentType });
      return r.isReversal ? t('commissions.voidOf', { type }) : type;
    };
    return [
      { ...text<CommissionMovementRow>('date', (r) => r.day), cell: (r) => format.date(r.day) },
      text('salesperson', (r) => r.salespersonName ?? t('unknown')),
      text('documentType', document),
      code('number', (r) => r.number),
      text('customer', (r) => r.customerName),
      moneyColumn('netSale', (r) => r.sales),
      {
        id: 'percent',
        header: t('columns.percent'),
        align: 'end',
        cell: (r) => <span className="whitespace-nowrap">{`${format.quantity(r.percent)} %`}</span>,
        csv: (r) => ({ decimal: String(r.percent) }),
      },
      moneyColumn('commission', (r) => r.amount, true),
    ];
  }, [t, format, moneyColumn, text, code]);
  return (
    <ReportTable
      report="commission-movements"
      filter={filter}
      columns={columns}
      getRowId={(r) => r.id}
      totals={(s) => [
        { label: t('columns.commission'), value: money(s.amount) },
        { label: t('columns.netSales'), value: money(s.sales) },
        { label: t('columns.movements'), value: format.number(s.movements) },
      ]}
    />
  );
}
