import { useInfiniteQuery, useQuery } from '@tanstack/react-query';
import { useCallback, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import {
  alertsKey,
  fetchAlerts,
  fetchCosts,
  fetchKardex,
  fetchStockable,
  kardexKey,
  useAcknowledgeAlert,
  type InventoryAlert,
  type KardexFilter,
} from './api';
import { productsKey } from '@/features/catalog/api';
import { useFormat } from '@/shared/i18n/useFormat';
import { useOrgContext } from '@/shared/layout/org';
import { cn } from '@/shared/lib/cn';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { Button } from '@/shared/ui/button';
import { DataTable } from '@/shared/ui/data-table/DataTable';
import type { DataTableColumn, DataTableQuery } from '@/shared/ui/data-table/types';
import { ServerExportButtons } from '@/shared/ui/data-table/ServerExportButtons';
import { ErrorState } from '@/shared/ui/ErrorState';
import { Field } from '@/shared/ui/field';
import { FreshnessNotice } from '@/shared/ui/FreshnessNotice';
import { Input, NativeSelect } from '@/shared/ui/input';
import { Card, PageHeader, Spinner } from '@/shared/ui/misc';
import { SearchSelect, type Choice } from '@/shared/ui/search-select';
import { toast } from '@/shared/ui/toast-store';

const isoToday = () => new Date().toISOString().slice(0, 10);
const firstOfMonth = () => `${isoToday().slice(0, 8)}01`;
const negative = (value: string | number) => String(value).startsWith('-');

/** Movimientos de un producto en un almacén con el saldo que deja cada uno, su costo y las alertas de recosteo. */
export function KardexPage() {
  const { t } = useTranslation('inventory');
  usePageTitle(t('kardex.title'));
  const warehouses = useOrgContext().data?.warehouses ?? [];
  const [product, setProduct] = useState<Choice | null>(null);
  const [warehouseId, setWarehouseId] = useState('');
  const [from, setFrom] = useState(firstOfMonth);
  const [to, setTo] = useState(isoToday);
  const filter: KardexFilter | null = product && warehouseId && from && to ? { productId: product.id, warehouseId, from, to } : null;

  return (
    <>
      <PageHeader title={t('kardex.title')} description={t('kardex.description')} />
      <div className="mb-4 grid max-w-4xl gap-4 sm:grid-cols-2">
        <SearchSelect
          label={t('stock.product')}
          searchLabel={t('stock.searchProduct')}
          emptyOption={t('kardex.chooseProduct')}
          queryKey={[...productsKey, 'stockable']}
          fetchPage={fetchStockable}
          value={product}
          onChange={setProduct}
        />
        <Field label={t('stock.warehouse')}>
          {(c) => (
            <NativeSelect {...c} value={warehouseId} onChange={(e) => setWarehouseId(e.target.value)}>
              <option value="">{t('kardex.chooseWarehouse')}</option>
              {warehouses.map((w) => (
                <option key={w.id} value={w.id}>{`${w.code} · ${w.name}`}</option>
              ))}
            </NativeSelect>
          )}
        </Field>
        <Field label={t('kardex.from')}>{(c) => <Input {...c} type="date" value={from} onChange={(e) => setFrom(e.target.value)} />}</Field>
        <Field label={t('kardex.to')}>{(c) => <Input {...c} type="date" value={to} onChange={(e) => setTo(e.target.value)} />}</Field>
      </div>
      {filter ? <KardexTable filter={filter} /> : <p className="text-sm text-muted-foreground">{t('kardex.chooseHint')}</p>}
      {product ? <Costs productId={product.id} /> : null}
      <Alerts />
    </>
  );
}

function KardexTable({ filter }: { filter: KardexFilter }) {
  const { t } = useTranslation('inventory');
  const format = useFormat();
  const kardex = useInfiniteQuery({
    queryKey: [...kardexKey, filter],
    queryFn: ({ pageParam, signal }) => fetchKardex(filter, pageParam, signal),
    initialPageParam: null as string | null,
    getNextPageParam: (last) => last.nextCursor ?? null,
  });
  if (kardex.isPending) return <Spinner label={t('common:table.loading')} />;
  if (kardex.isError) return <ErrorState error={kardex.error} onRetry={() => void kardex.refetch()} />;
  const [first] = kardex.data.pages;
  const lines = kardex.data.pages.flatMap((p) => p.lines);
  const quantity = (value: string | number) => (
    <span className={cn('whitespace-nowrap', negative(value) && 'text-destructive')}>{format.quantity(value)}</span>
  );
  const money = (value: string | number) => (
    <span className={cn('whitespace-nowrap', negative(value) && 'text-destructive')}>{format.number(value, { maximumFractionDigits: 2 })}</span>
  );
  return (
    <>
      <FreshnessNotice dataAsOf={first?.dataAsOf} />
      <div className="mb-3 flex">
        <ServerExportButtons list="inventory.kardex" parameters={() => ({ ...filter })} />
      </div>
      <Card className="mb-6 overflow-x-auto">
        <table className="w-full text-sm">
          <caption className="sr-only">{t('kardex.title')}</caption>
          <thead className="border-b border-border text-left">
            <tr>
              {['date', 'kind', 'document', 'lot', 'quantity', 'unitCost', 'value', 'balanceQuantity', 'balanceValue'].map((id) => (
                <th key={id} scope="col" className={cn('py-2 pr-4 font-medium', !['date', 'kind', 'document', 'lot'].includes(id) && 'text-right')}>
                  {t(`kardex.${id}`)}
                </th>
              ))}
            </tr>
          </thead>
          <tbody>
            <tr className="border-b border-border bg-muted/40">
              <td colSpan={7} className="py-2 pr-4 font-medium">
                {first?.snapshotEnd ? t('kardex.openingFrom', { date: format.date(first.snapshotEnd) }) : t('kardex.opening')}
              </td>
              <td className="py-2 pr-4 text-right">{quantity(first?.openingQuantity ?? 0)}</td>
              <td className="py-2 pr-4 text-right">{money(first?.openingValue ?? 0)}</td>
            </tr>
            {lines.map((line) => (
              <tr key={line.movementId} className="border-b border-border last:border-0">
                <td className="py-2 pr-4 whitespace-nowrap">{format.date(line.postingDate)}</td>
                <td className="py-2 pr-4">{t(`kinds.${line.kind}`, { defaultValue: line.kind })}</td>
                <td className="py-2 pr-4 font-mono text-xs">{t(`sources.${line.sourceType}`, { defaultValue: line.sourceType })}</td>
                <td className="py-2 pr-4">{line.lotNumber ?? '—'}</td>
                <td className="py-2 pr-4 text-right">{quantity(line.qtyBase)}</td>
                <td className="py-2 pr-4 text-right">{money(line.unitCost)}</td>
                <td className="py-2 pr-4 text-right">{money(line.value)}</td>
                <td className="py-2 pr-4 text-right font-medium">{quantity(line.balanceQuantity)}</td>
                <td className="py-2 pr-4 text-right font-medium">{money(line.balanceValue)}</td>
              </tr>
            ))}
            {lines.length === 0 ? (
              <tr>
                <td colSpan={9} className="py-4 text-center text-muted-foreground">{t('kardex.empty')}</td>
              </tr>
            ) : null}
          </tbody>
        </table>
        {kardex.hasNextPage ? (
          <div className="mt-3 flex justify-center">
            <Button variant="outline" size="sm" disabled={kardex.isFetchingNextPage} onClick={() => void kardex.fetchNextPage()}>
              {t('kardex.more')}
            </Button>
          </div>
        ) : null}
      </Card>
    </>
  );
}

function Costs({ productId }: { productId: string }) {
  const { t } = useTranslation('inventory');
  const format = useFormat();
  const warehouses = useOrgContext().data?.warehouses ?? [];
  const costs = useQuery({ queryKey: [...kardexKey, 'costs', productId], queryFn: ({ signal }) => fetchCosts(productId, signal) });
  if (!costs.data?.length) return null;
  return (
    <Card aria-label={t('costs.title')} className="mb-6 overflow-x-auto">
      <h2 className="mb-2 font-semibold">{t('costs.title')}</h2>
      <table className="w-full text-sm">
        <caption className="sr-only">{t('costs.title')}</caption>
        <thead className="border-b border-border text-left">
          <tr>
            <th scope="col" className="py-2 pr-4 font-medium">{t('costs.scope')}</th>
            {['quantity', 'value', 'averageCost', 'lastCost'].map((id) => (
              <th key={id} scope="col" className="py-2 pr-4 text-right font-medium">{t(`costs.${id}`)}</th>
            ))}
            <th scope="col" className="py-2 pr-4 font-medium">{t('costs.recostFrom')}</th>
          </tr>
        </thead>
        <tbody>
          {costs.data.map((c) => (
            <tr key={`${c.companyId}-${c.warehouseId ?? ''}`} className="border-b border-border last:border-0">
              <td className="py-2 pr-4">{c.warehouseId ? (warehouses.find((w) => w.id === c.warehouseId)?.code ?? c.warehouseId) : t('costs.company')}</td>
              <td className="py-2 pr-4 text-right">{format.quantity(c.quantity)}</td>
              <td className="py-2 pr-4 text-right">{format.number(c.value, { maximumFractionDigits: 2 })}</td>
              <td className="py-2 pr-4 text-right">{format.number(c.averageCost, { maximumFractionDigits: 4 })}</td>
              <td className="py-2 pr-4 text-right">{format.number(c.lastCost, { maximumFractionDigits: 4 })}</td>
              <td className="py-2 pr-4">{c.recostFrom ? format.date(c.recostFrom) : '—'}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </Card>
  );
}

function Alerts() {
  const { t } = useTranslation('inventory');
  const format = useFormat();
  const acknowledge = useAcknowledgeAlert();
  const fetchPage = useCallback((query: DataTableQuery, signal: AbortSignal) => fetchAlerts(false, query, signal), []);
  const columns = useMemo<DataTableColumn<InventoryAlert>[]>(
    () => [
      { id: 'date', header: t('alerts.date'), cell: (a) => format.date(a.alertDate), csv: (a) => a.alertDate },
      { id: 'kind', header: t('alerts.kind'), cell: (a) => t(`alerts.kinds.${a.kind}`, { defaultValue: a.kind }), csv: (a) => a.kind },
      {
        id: 'amount',
        header: t('alerts.amount'),
        align: 'end',
        cell: (a) => format.number(a.amount, { maximumFractionDigits: 2 }),
        csv: (a) => ({ decimal: String(a.amount) }),
      },
      {
        id: 'actions',
        header: t('alerts.actions'),
        cell: (a) => (
          <Button
            size="sm"
            variant="outline"
            disabled={acknowledge.isPending}
            onClick={() => acknowledge.mutate({ id: a.id }, { onSuccess: () => toast({ title: t('alerts.acknowledged'), variant: 'success' }) })}
          >
            {t('alerts.acknowledge')}
          </Button>
        ),
        csv: () => null,
      },
    ],
    [t, format, acknowledge],
  );
  return (
    <section aria-label={t('alerts.title')}>
      <h2 className="mb-2 font-semibold">{t('alerts.title')}</h2>
      <DataTable
        caption={t('alerts.title')}
        columns={columns}
        queryKey={[...alertsKey, 'open']}
        fetchPage={fetchPage}
        getRowId={(a) => a.id}
        searchable={false}
        exportFileName={t('alerts.exportFileName')}
      />
    </section>
  );
}
