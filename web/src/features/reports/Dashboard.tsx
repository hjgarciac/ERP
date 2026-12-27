import { useQuery } from '@tanstack/react-query';
import { Link, type LinkProps } from '@tanstack/react-router';
import { useTranslation } from 'react-i18next';
import { fetchDashboard, reportsKey } from './api';
import { useReportColumns } from './columns';
import { BranchFilter, FilterBar } from './filters';
import { useReportFilter } from './useReportFilter';
import { useFormat } from '@/shared/i18n/useFormat';
import { useActiveOrg } from '@/shared/layout/org';
import { ErrorState } from '@/shared/ui/ErrorState';
import { FreshnessNotice } from '@/shared/ui/FreshnessNotice';
import { Card, Spinner } from '@/shared/ui/misc';

const REFRESH_MS = 60_000;

interface Indicator {
  id: string;
  to: LinkProps['to'];
  value: string;
  detail: string;
}

/** Los seis indicadores de la empresa. El servidor omite los que el usuario no puede ver. */
export function Dashboard() {
  const { t } = useTranslation('reports');
  const format = useFormat();
  const companyId = useActiveOrg()?.company.id;
  const [filter, change] = useReportFilter();
  const { money } = useReportColumns();
  const branchId = filter.branchId ?? '';
  const found = useQuery({
    queryKey: [...reportsKey, 'dashboard', companyId ?? null, branchId],
    queryFn: ({ signal }) => fetchDashboard(companyId!, branchId, signal),
    enabled: Boolean(companyId),
    refetchInterval: (q) => (q.state.status === 'error' ? false : REFRESH_MS),
    meta: { suppressErrorToast: true },
  });
  if (!companyId) return null;

  const data = found.data;
  // Sin ventas antes no hay con qué comparar: un porcentaje no diría nada.
  const compare = (total: number | string, previous: number | string, versus: string) => {
    const [now, before] = [Number(total), Number(previous)];
    if (before <= 0) return t('dashboard.noPrevious', { versus });
    return t('dashboard.change', { change: format.number((now - before) / before, { style: 'percent', signDisplay: 'exceptZero', maximumFractionDigits: 1 }), versus });
  };
  const sold = (id: 'salesToday' | 'salesMonth'): Indicator | null => {
    const sales = data?.[id];
    return sales
      ? { id, to: '/reports/sales', value: money(sales.total), detail: `${t('dashboard.documents', { count: Number(sales.documents) })} · ${compare(sales.total, sales.previous, t(`dashboard.versus.${id}`))}` }
      : null;
  };
  const owed = (id: 'receivable' | 'payable', to: LinkProps['to']): Indicator | null => {
    const balance = data?.[id];
    return balance ? { id, to, value: money(balance.pending), detail: t('dashboard.overdue', { amount: money(balance.overdue) }) } : null;
  };
  const indicators = [
    sold('salesToday'),
    sold('salesMonth'),
    owed('receivable', '/reports/receivables-aging'),
    owed('payable', '/reports/payables-aging'),
    data?.stock ? { id: 'stock', to: '/reports/stock-valuation' as const, value: money(data.stock.value), detail: t('dashboard.products', { count: Number(data.stock.products) }) } : null,
    data?.belowMinimum != null
      ? { id: 'belowMinimum', to: '/reports/replenishment' as const, value: format.number(data.belowMinimum), detail: t('dashboard.belowMinimumHelp') }
      : null,
  ].filter((i) => i !== null);

  return (
    <section aria-label={t('dashboard.title')} className="mb-8">
      <h2 className="mb-3 text-lg font-semibold">{t('dashboard.title')}</h2>
      <FilterBar>
        <BranchFilter filter={filter} onChange={change} />
      </FilterBar>
      <FreshnessNotice dataAsOf={data?.dataAsOf} building={data?.building ?? false} />
      {found.isPending ? <Spinner label={t('common:table.loading')} /> : null}
      {found.isError && !data ? <ErrorState error={found.error} onRetry={() => void found.refetch()} /> : null}
      {data && indicators.length === 0 ? <p className="text-sm text-muted-foreground">{t('dashboard.empty')}</p> : null}
      <ul className="grid gap-4 sm:grid-cols-2 xl:grid-cols-3">
        {indicators.map((i) => (
          <li key={i.id}>
            <Card aria-labelledby={`indicator-${i.id}`} className="relative h-full hover:bg-muted/40">
              <h3 id={`indicator-${i.id}`} className="text-sm font-medium text-muted-foreground">
                <Link to={i.to} className="after:absolute after:inset-0 after:rounded-lg hover:underline">{t(`dashboard.${i.id}`)}</Link>
              </h3>
              <p className="mt-1 text-2xl font-semibold tracking-tight">{i.value}</p>
              <p className="mt-1 text-sm text-muted-foreground">{i.detail}</p>
            </Card>
          </li>
        ))}
      </ul>
    </section>
  );
}
