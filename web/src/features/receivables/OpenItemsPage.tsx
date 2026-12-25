import { useQuery } from '@tanstack/react-query';
import { Link } from '@tanstack/react-router';
import { Plus } from 'lucide-react';
import { useCallback, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { sumDecimals } from './amounts';
import {
  agingKey,
  createPermission,
  fetchAging,
  fetchItem,
  fetchItems,
  itemKey,
  itemsKey,
  kindOf,
  partyChoices,
  permissions,
  type AgingRow,
  type OpenItem,
  type Side,
} from './api';
import { Allocations, ApplyCredit } from './Allocations';
import { usePermissions } from '@/shared/auth/me';
import { todayIn } from '@/shared/i18n/today';
import { useFormat } from '@/shared/i18n/useFormat';
import { useActiveOrg, useOrgReady } from '@/shared/layout/org';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { Button } from '@/shared/ui/button';
import { DataTable } from '@/shared/ui/data-table/DataTable';
import type { DataTableColumn, DataTableQuery } from '@/shared/ui/data-table/types';
import { ErrorState } from '@/shared/ui/ErrorState';
import { FormDialog, TextField } from '@/shared/ui/form-dialog';
import { Badge, Card, PageHeader, Spinner } from '@/shared/ui/misc';
import { Tabs, TabsContent, TabsList, TabsTrigger } from '@/shared/ui/tabs';

/** Cuentas por cobrar: lo que deben los clientes, y su antigüedad. */
export const ReceivablePage = () => <OpenItemsPage side="receivable" />;
/** Cuentas por pagar: lo que se debe a los proveedores, y su antigüedad. */
export const PayablePage = () => <OpenItemsPage side="payable" />;

function OpenItemsPage({ side }: { side: Side }) {
  const { t } = useTranslation('receivables');
  usePageTitle(t(`${side}.title`));
  const can = usePermissions();
  const kind = kindOf[side];
  return (
    <>
      <PageHeader
        title={t(`${side}.title`)}
        description={t(`${side}.description`)}
        actions={
          can(createPermission[kind]) ? (
            <Button asChild>
              <Link to={kind === 'receipts' ? '/receivables/receipts/new' : '/receivables/disbursements/new'}>
                <Plus aria-hidden />
                {t(`${kind}.new`)}
              </Link>
            </Button>
          ) : undefined
        }
      />
      <Tabs defaultValue="items">
        <TabsList>
          <TabsTrigger value="items">{t('tabs.items')}</TabsTrigger>
          <TabsTrigger value="aging">{t('tabs.aging')}</TabsTrigger>
        </TabsList>
        <TabsContent value="items">
          <Items side={side} />
        </TabsContent>
        <TabsContent value="aging">
          <AgingReport side={side} />
        </TabsContent>
      </Tabs>
    </>
  );
}

/** Se abre con lo que falta por cobrar o pagar; quitar el filtro muestra también lo saldado. */
const openOnly = { balance: 'open' };

function Items({ side }: { side: Side }) {
  const { t } = useTranslation('receivables');
  const format = useFormat();
  const today = todayIn(format.timeZone);
  const branchId = useActiveOrg()?.branch?.id;
  const orgReady = useOrgReady();
  const [open, setOpen] = useState<string | null>(null);
  const fetchPage = useCallback((query: DataTableQuery, signal: AbortSignal) => fetchItems(side, branchId, query, signal), [side, branchId]);

  const columns = useMemo<DataTableColumn<OpenItem>[]>(() => {
    // Un abono (anticipo, nota crédito) resta: se muestra en negativo.
    const signed = (i: OpenItem, value: number | string) => (i.nature === 'credit' && Number(value) !== 0 ? `-${value}` : String(value));
    return [
      {
        id: 'number',
        header: t('items.number'),
        cell: (i) => (
          <button type="button" className="text-primary underline-offset-4 hover:underline" onClick={() => setOpen(i.id)}>
            {i.number ?? '—'}
          </button>
        ),
        csv: (i) => i.number ?? '',
      },
      { id: 'type', header: t('items.type'), cell: (i) => t(`sources.${i.sourceType}`, { defaultValue: i.sourceType }), csv: (i) => t(`sources.${i.sourceType}`, { defaultValue: i.sourceType }) },
      { id: 'party', header: t(`${side}.party`), cell: (i) => i.partyName ?? '—', csv: (i) => i.partyName ?? '', filter: { type: 'choice', source: partyChoices[side] } },
      { id: 'date', header: t('items.date'), cell: (i) => format.date(i.documentDate), csv: (i) => i.documentDate },
      {
        id: 'dueDate',
        header: t('items.dueDate'),
        cell: (i) => (
          <span className="inline-flex flex-wrap items-center gap-1">
            {format.date(i.dueDate)}
            {i.nature === 'charge' && !i.cancelled && Number(i.balance) > 0 && i.dueDate < today ? (
              <Badge className="border-destructive text-destructive">{t('items.overdue')}</Badge>
            ) : null}
          </span>
        ),
        csv: (i) => i.dueDate,
      },
      { id: 'amount', header: t('items.amount'), align: 'end', cell: (i) => format.money(signed(i, i.amount), i.currency), csv: (i) => signed(i, i.amount) },
      {
        id: 'balance',
        header: t('items.balance'),
        align: 'end',
        cell: (i) => (i.cancelled ? <Badge>{t('items.cancelled')}</Badge> : format.money(signed(i, i.balance), i.currency)),
        csv: (i) => (i.cancelled ? '0' : signed(i, i.balance)),
        filter: { type: 'select', options: [{ value: 'open', label: t('items.withBalance') }] },
      },
      { id: 'currency', header: t('items.currency'), cell: (i) => i.currency, csv: (i) => i.currency },
    ];
  }, [t, format, side, today]);

  return (
    <>
      <DataTable
        key={branchId ?? ''}
        waiting={!orgReady}
        caption={t(`${side}.title`)}
        columns={columns}
        queryKey={[...itemsKey(side), branchId ?? null]}
        fetchPage={fetchPage}
        getRowId={(i) => i.id}
        searchable={false}
        initialFilters={openOnly}
        exportFileName={side === 'receivable' ? 'cuentas-por-cobrar' : 'cuentas-por-pagar'}
        onRowClick={(i) => setOpen(i.id)}
      />
      <FormDialog open={open !== null} title={t('detail.title')} description={t('detail.description')} onClose={() => setOpen(null)} wide>
        {open ? <ItemDetail side={side} id={open} /> : null}
      </FormDialog>
    </>
  );
}

/** La partida con sus vencimientos y aplicaciones: desde aquí se aplica un saldo a favor o se desaplica un pago. */
function ItemDetail({ side, id }: { side: Side; id: string }) {
  const { t } = useTranslation('receivables');
  const format = useFormat();
  const can = usePermissions();
  const found = useQuery({ queryKey: itemKey(side, id), queryFn: ({ signal }) => fetchItem(side, id, signal) });
  if (found.isPending) return <Spinner label={t('common:table.loading')} />;
  if (found.isError) return <ErrorState error={found.error} onRetry={() => void found.refetch()} />;
  const { item, installments, allocations } = found.data;
  const canApply = can(permissions.applicationCreate);
  return (
    <div className="space-y-5">
      <dl className="grid gap-x-4 gap-y-1 text-sm sm:grid-cols-3">
        <Fact label={t('items.number')}>{`${item.number ?? '—'} · ${t(`sources.${item.sourceType}`, { defaultValue: item.sourceType })}`}</Fact>
        <Fact label={t(`${side}.party`)}>{item.partyName ?? '—'}</Fact>
        <Fact label={t('items.dueDate')}>{format.date(item.dueDate)}</Fact>
        <Fact label={t('items.amount')}>{format.money(item.amount, item.currency)}</Fact>
        <Fact label={t('detail.applied')}>{format.money(item.applied, item.currency)}</Fact>
        <Fact label={t('items.balance')}>{format.money(item.balance, item.currency)}</Fact>
      </dl>
      {item.indexed ? <p className="text-xs text-muted-foreground">{t('detail.indexed', { currency: item.currency, document: item.documentCurrency ?? '' })}</p> : null}
      {installments.length > 1 ? (
        <section className="space-y-1 text-sm">
          <h3 className="font-medium">{t('detail.installments')}</h3>
          <ul>
            {installments.map((i) => (
              <li key={i.number}>{`${i.number} · ${format.date(i.dueDate)} · ${format.money(i.amount, item.currency)}`}</li>
            ))}
          </ul>
        </section>
      ) : null}
      <Allocations side={side} item={item} allocations={allocations} canReverse={canApply} />
      {item.nature === 'credit' && !item.cancelled && Number(item.balance) > 0 && canApply ? <ApplyCredit side={side} credit={item} /> : null}
    </div>
  );
}

const Fact = ({ label, children }: { label: string; children: string }) => (
  <div>
    <dt className="text-muted-foreground">{label}</dt>
    <dd className="tabular-nums">{children}</dd>
  </div>
);

const buckets = ['current', 'days1To30', 'days31To60', 'days61To90', 'over90', 'credits', 'total'] as const;

/** Cuánto se debe por tercero y moneda según cuántos días lleva vencido, a una fecha. */
function AgingReport({ side }: { side: Side }) {
  const { t } = useTranslation('receivables');
  const format = useFormat();
  const companyId = useActiveOrg()?.company.id;
  const [asOf, setAsOf] = useState(() => todayIn(format.timeZone));
  const report = useQuery({
    queryKey: [...agingKey(side), companyId ?? null, asOf],
    queryFn: ({ signal }) => fetchAging(side, companyId, asOf, signal),
    enabled: asOf !== '',
  });
  const rows = report.data ?? [];
  const currencies = [...new Set(rows.map((r) => r.currency))];
  const signed = (bucket: (typeof buckets)[number], value: number | string) => (bucket === 'credits' && Number(value) !== 0 ? `-${value}` : value);
  const cells = (row: Pick<AgingRow, (typeof buckets)[number]>, currency: string) =>
    buckets.map((b) => (
      <td key={b} className="p-2 text-right tabular-nums">
        {Number(row[b]) === 0 ? '—' : format.money(signed(b, row[b]), currency)}
      </td>
    ));
  return (
    <div className="space-y-4">
      <div className="max-w-52">
        <TextField label={t('aging.asOf')} type="date" value={asOf} onChange={setAsOf} />
      </div>
      {report.isLoading ? <Spinner label={t('common:table.loading')} /> : null}
      {report.isError ? <ErrorState error={report.error} onRetry={() => void report.refetch()} /> : null}
      {report.isSuccess && rows.length === 0 ? <p className="text-sm text-muted-foreground">{t('aging.empty')}</p> : null}
      {rows.length > 0 ? (
        <Card className="overflow-x-auto p-0">
          <table className="w-full text-sm">
            <caption className="sr-only">{t('aging.caption')}</caption>
            <thead>
              <tr className="text-left text-muted-foreground">
                <th scope="col" className="p-2">{t(`${side}.party`)}</th>
                {buckets.map((b) => (
                  <th key={b} scope="col" className="p-2 text-right">{t(`aging.${b}`)}</th>
                ))}
              </tr>
            </thead>
            <tbody>
              {rows.map((r) => (
                <tr key={`${r.partyId}-${r.currency}`} className="border-t border-border">
                  <th scope="row" className="p-2 text-left font-normal">{r.partyName ?? '—'}</th>
                  {cells(r, r.currency)}
                </tr>
              ))}
            </tbody>
            <tfoot>
              {currencies.map((currency) => {
                const own = rows.filter((r) => r.currency === currency);
                const total = Object.fromEntries(buckets.map((b) => [b, sumDecimals(own.map((r) => r[b]))])) as Record<(typeof buckets)[number], string>;
                return (
                  <tr key={currency} className="border-t-2 border-border font-medium">
                    <th scope="row" className="p-2 text-left">{t('aging.totalOf', { currency })}</th>
                    {cells(total, currency)}
                  </tr>
                );
              })}
            </tfoot>
          </table>
        </Card>
      ) : null}
    </div>
  );
}
