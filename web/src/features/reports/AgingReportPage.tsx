import { useId, useMemo } from 'react';
import { useTranslation } from 'react-i18next';
import type { AgingRow } from './api';
import { useReportColumns } from './columns';
import { BranchFilter, DateFilter, FilterBar } from './filters';
import { ReportScreen, ReportTable } from './ReportTable';
import { useReportFilter } from './useReportFilter';
import { partySource, permissions as partiesPermissions } from '@/features/parties/api';
import { usePermissions } from '@/shared/auth/me';
import { todayIn } from '@/shared/i18n/today';
import { useFormat } from '@/shared/i18n/useFormat';
import { ChoiceFilter } from '@/shared/ui/data-table/ChoiceFilter';
import type { DataTableColumn } from '@/shared/ui/data-table/types';

type AgingReport = 'receivables-aging' | 'payables-aging';

const parties = { 'receivables-aging': partySource('customer'), 'payables-aging': partySource('supplier') };

/** Lo que deben los clientes, por los días que lleva vencido. */
export const ReceivablesAgingPage = () => <AgingReportPage report="receivables-aging" party="customer" />;
/** Lo que se debe a los proveedores, por los días que lleva vencido. */
export const PayablesAgingPage = () => <AgingReportPage report="payables-aging" party="supplier" />;

function AgingReportPage({ report, party }: { report: AgingReport; party: 'customer' | 'supplier' }) {
  const { t } = useTranslation('reports');
  const id = useId();
  const canChooseParty = usePermissions()(partiesPermissions.read);
  const { timeZone } = useFormat();
  const [filter, change] = useReportFilter({ asOf: todayIn(timeZone) });
  const { money, moneyColumn, text, code } = useReportColumns();
  const columns = useMemo<DataTableColumn<AgingRow>[]>(
    () => [
      code('identification', (r) => r.identification),
      text(party, (r) => r.name),
      moneyColumn('current', (r) => r.current),
      moneyColumn('days1To30', (r) => r.days1To30),
      moneyColumn('days31To60', (r) => r.days31To60),
      moneyColumn('days61To90', (r) => r.days61To90),
      moneyColumn('over90', (r) => r.over90),
      moneyColumn('credits', (r) => r.credits),
      moneyColumn('balance', (r) => r.balance, true),
    ],
    [party, moneyColumn, text, code],
  );
  return (
    <ReportScreen
      report={report}
      filters={
        <FilterBar>
          <BranchFilter filter={filter} onChange={change} />
          {canChooseParty ? (
            <ChoiceFilter id={id} label={t(`filters.${party}`)} source={parties[report]} value={filter.partyId ?? ''} onChange={(partyId) => change({ partyId })} />
          ) : null}
          <DateFilter label={t('filters.asOf')} value={filter.asOf ?? ''} onChange={(asOf) => change({ asOf })} />
        </FilterBar>
      }
    >
      <ReportTable
        report={report}
        filter={filter}
        columns={columns}
        getRowId={(r) => r.partyId}
        totals={(s) => (['balance', 'current', 'days1To30', 'days31To60', 'days61To90', 'over90', 'credits'] as const).map((b) => ({ label: t(`columns.${b}`), value: money(s[b]) }))}
      />
    </ReportScreen>
  );
}
