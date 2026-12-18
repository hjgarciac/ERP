import { useQuery } from '@tanstack/react-query';
import { Link } from '@tanstack/react-router';
import { Eye, Pencil, Plus, Zap } from 'lucide-react';
import { useCallback, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import {
  createPermission,
  documentsKey,
  fetchSalesDocument,
  fetchSalesDocuments,
  isEditableDraft,
  permissions,
  useCancelOrder,
  useConvertQuote,
  useInvoiceOrder,
  useIssueSalesDocument,
  type SalesKind,
  type SalesSummary,
} from './api';
import { Totals } from './QuickInvoicePage';
import { useWarehouses } from '@/features/inventory/api';
import { usePermissions } from '@/shared/auth/me';
import { useFormat } from '@/shared/i18n/useFormat';
import { useActiveOrg } from '@/shared/layout/org';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { Button } from '@/shared/ui/button';
import { DataTable } from '@/shared/ui/data-table/DataTable';
import type { DataTableColumn, DataTableQuery } from '@/shared/ui/data-table/types';
import { ErrorState } from '@/shared/ui/ErrorState';
import { FormDialog, FormShell, TextField } from '@/shared/ui/form-dialog';
import { Badge, PageHeader, Spinner } from '@/shared/ui/misc';
import { toast } from '@/shared/ui/toast-store';

const statuses: Record<SalesKind, string[]> = {
  quotes: ['draft', 'issued', 'voided'],
  orders: ['draft', 'issued', 'cancelled'],
  invoices: ['draft', 'issued', 'voided'],
};

export const QuotesPage = () => <SalesDocumentsPage kind="quotes" />;
export const OrdersPage = () => <SalesDocumentsPage kind="orders" />;
export const InvoicesPage = () => <SalesDocumentsPage kind="invoices" />;

/** Documentos de venta de la sucursal activa, con su detalle y lo que se puede hacer con cada uno. */
function SalesDocumentsPage({ kind }: { kind: SalesKind }) {
  const { t } = useTranslation('sales');
  usePageTitle(t(`${kind}.title`));
  const format = useFormat();
  const can = usePermissions();
  const branchId = useActiveOrg()?.branch?.id;
  const [open, setOpen] = useState<string | null>(null);
  const fetchPage = useCallback((query: DataTableQuery, signal: AbortSignal) => fetchSalesDocuments(kind, branchId, query, signal), [kind, branchId]);

  const columns = useMemo<DataTableColumn<SalesSummary>[]>(
    () => [
      { id: 'number', header: t('list.number'), cell: (d) => d.number ?? t('list.draft'), csv: (d) => d.number ?? '' },
      { id: 'date', header: t('list.date'), cell: (d) => (d.documentDate ? format.date(d.documentDate) : '—'), csv: (d) => d.documentDate ?? '' },
      {
        id: 'status',
        header: t('list.status'),
        cell: (d) => (
          <span className="inline-flex flex-wrap gap-1">
            <Badge>{t(`status.${d.status}`)}</Badge>
            <InvoicingBadge invoicing={d.invoicing} />
          </span>
        ),
        csv: (d) => [t(`status.${d.status}`), ...(d.invoicing ? [t(`invoicing.${d.invoicing}`)] : [])].join(' · '),
        filter: { type: 'select', options: statuses[kind].map((s) => ({ value: s, label: t(`status.${s}`) })) },
      },
      {
        id: 'units',
        header: t('list.units'),
        align: 'end',
        cell: (d) => (d.units == null ? '—' : format.quantity(d.units)),
        csv: (d) => (d.units == null ? '' : String(d.units)),
      },
      {
        id: 'total',
        header: t('list.total'),
        align: 'end',
        cell: (d) => format.money(d.total, d.currency),
        csv: (d) => String(d.total),
      },
      {
        id: 'reference',
        header: t('list.referenceTotal'),
        align: 'end',
        cell: (d) => (d.referenceCurrency && d.referenceTotal !== null ? format.money(d.referenceTotal, d.referenceCurrency) : '—'),
        csv: (d) => (d.referenceTotal === null ? '' : String(d.referenceTotal)),
      },
      {
        id: 'actions',
        header: t('list.actions'),
        cell: (d) => (
          <Button variant="ghost" size="sm" aria-label={t('list.open', { number: d.number ?? t('list.draft') })} onClick={() => setOpen(d.id)}>
            <Eye aria-hidden />
            {t('list.see')}
          </Button>
        ),
      },
    ],
    [t, format, kind],
  );

  return (
    <>
      <PageHeader
        title={t(`${kind}.title`)}
        description={t(`${kind}.description`)}
        actions={
          kind === 'invoices' && can(permissions.invoiceCreate) ? (
            <Button asChild>
              <Link to="/sales/quick-invoice">
                <Zap aria-hidden />
                {t('quick.title')}
              </Link>
            </Button>
          ) : kind === 'quotes' && can(permissions.quoteCreate) ? (
            <Button asChild>
              <Link to="/sales/quotes/new">
                <Plus aria-hidden />
                {t('quotes.new')}
              </Link>
            </Button>
          ) : kind === 'orders' && can(permissions.orderCreate) ? (
            <Button asChild>
              <Link to="/sales/orders/new">
                <Plus aria-hidden />
                {t('orders.new')}
              </Link>
            </Button>
          ) : null
        }
      />
      <DataTable
        key={branchId ?? ''}
        caption={t(`${kind}.title`)}
        columns={columns}
        queryKey={[...documentsKey(kind), branchId ?? null]}
        fetchPage={fetchPage}
        getRowId={(d) => d.id}
        searchable={false}
        exportFileName={t(`${kind}.title`)}
      />
      <FormDialog open={open !== null} title={t(`detail.title.${kind}`)} description={t(`${kind}.description`)} onClose={() => setOpen(null)}>
        {open ? <DocumentDetail kind={kind} id={open} onDone={() => setOpen(null)} /> : null}
      </FormDialog>
    </>
  );
}

const editLink = {
  quotes: '/sales/quotes/$id/edit',
  orders: '/sales/orders/$id/edit',
  invoices: '/sales/invoices/$id/edit',
} as const;

function DocumentDetail({ kind, id, onDone }: { kind: SalesKind; id: string; onDone: () => void }) {
  const { t } = useTranslation('sales');
  const format = useFormat();
  const can = usePermissions();
  const document = useQuery({ queryKey: [...documentsKey(kind), 'detail', id], queryFn: ({ signal }) => fetchSalesDocument(kind, id, signal) });
  const issue = useIssueSalesDocument(kind);
  const convert = useConvertQuote();
  const invoice = useInvoiceOrder();
  const warehouses = useWarehouses();
  const [cancelling, setCancelling] = useState(false);
  if (document.isPending) return <Spinner label={t('common:table.loading')} />;
  if (document.isError) return <ErrorState error={document.error} onRetry={() => void document.refetch()} />;
  const doc = document.data;
  const { header } = doc;
  const done = (title: string) => () => {
    toast({ variant: 'success', title });
    onDone();
  };
  // Cada línea guarda su almacén; casi siempre es uno solo. Uno fuera del alcance del usuario se muestra por su id.
  const warehouseNames = [...new Set(doc.lines.map((l) => l.warehouseId).filter((w): w is string => !!w))].map((wid) => {
    const w = warehouses.find((x) => x.id === wid);
    return w ? `${w.code} · ${w.name}` : wid;
  });
  const pending = doc.pending?.some((p) => Number(p.pending) > 0) ?? false;
  const error = issue.error ?? convert.error ?? invoice.error;

  if (cancelling) return <CancelOrder id={id} rowVersion={header.rowVersion} onDone={done(t('detail.cancelled'))} />;
  return (
    <div className="space-y-4">
      <p className="text-sm">
        <Badge>{t(`status.${header.status}`)}</Badge> <InvoicingBadge invoicing={header.invoicing} /> {header.number ?? t('list.draft')}
        {doc.validUntil ? ` · ${t('detail.validUntil', { date: format.date(doc.validUntil) })}` : null}
        {` · ${t(`payment.${doc.paymentKind}`)}`}
      </p>
      {warehouseNames.length > 0 ? (
        <p className="text-sm text-muted-foreground">
          {t('detail.warehouse', { count: warehouseNames.length, names: warehouseNames.join(', ') })}
        </p>
      ) : null}
      <table className="w-full text-sm">
        <caption className="sr-only">{t('quick.lines')}</caption>
        <thead className="border-b border-border text-left">
          <tr>
            <th scope="col" className="py-1 pr-2 font-medium">{t('quick.product')}</th>
            <th scope="col" className="py-1 pr-2 text-right font-medium">{t('quick.quantity')}</th>
            {doc.pending ? <th scope="col" className="py-1 pr-2 text-right font-medium">{t('detail.pending')}</th> : null}
            <th scope="col" className="py-1 text-right font-medium">{t('quick.lineTotal')}</th>
          </tr>
        </thead>
        <tbody>
          {doc.lines.map((line) => (
            <tr key={line.id} className="border-b border-border last:border-0">
              <td className="py-1 pr-2">
                {line.description}
                {(line.lots ?? []).map((lot) => (
                  <div key={`${lot.productId}-${lot.lotNumber}-${lot.reserved}`} className="text-xs text-muted-foreground">
                    {t(lot.reserved ? 'detail.lotReserved' : 'detail.lot', {
                      lot: lot.lotNumber,
                      quantity: format.quantity(lot.quantity),
                      expires: lot.expiresOn ? format.date(lot.expiresOn) : t('detail.noExpiry'),
                    })}
                  </div>
                ))}
              </td>
              <td className="py-1 pr-2 text-right tabular-nums">{format.quantity(line.quantity)}</td>
              {doc.pending ? (
                <td className="py-1 pr-2 text-right tabular-nums">
                  {format.quantity(doc.pending.find((p) => p.lineId === line.id)?.pending ?? 0)}
                </td>
              ) : null}
              <td className="py-1 text-right tabular-nums">{format.money(line.total, header.currency)}</td>
            </tr>
          ))}
        </tbody>
      </table>
      <Totals calculation={doc} loading={false} />
      {error ? <ErrorState error={error} /> : null}
      <div className="flex flex-wrap justify-end gap-2">
        {/* Solo el borrador se edita (emitido es inmutable y se corrige con otro documento), y no si sus líneas vienen de otro. */}
        {isEditableDraft(doc) && can(createPermission[kind]) ? (
          <Button variant="outline" asChild>
            <Link to={editLink[kind]} params={{ id }}>
              <Pencil aria-hidden />
              {t('detail.edit')}
            </Link>
          </Button>
        ) : null}
        {header.status === 'draft' && can(kind === 'quotes' ? permissions.quoteCreate : kind === 'orders' ? permissions.orderCreate : permissions.invoiceCreate) ? (
          <Button disabled={issue.isPending} onClick={() => issue.mutate({ id, rowVersion: header.rowVersion }, { onSuccess: done(t('detail.issued')) })}>
            {t('detail.issue')}
          </Button>
        ) : null}
        {kind === 'quotes' && header.status === 'issued' && can(permissions.orderCreate) ? (
          <Button disabled={convert.isPending} onClick={() => convert.mutate({ quoteId: id }, { onSuccess: done(t('detail.converted')) })}>
            {t('detail.convert')}
          </Button>
        ) : null}
        {kind === 'orders' && header.status === 'issued' && pending && can(permissions.invoiceCreate) ? (
          <Button disabled={invoice.isPending} onClick={() => invoice.mutate({ orderId: id }, { onSuccess: done(t('detail.invoiced')) })}>
            {t('detail.invoicePending')}
          </Button>
        ) : null}
        {kind === 'orders' && header.status === 'issued' && (header.invoicing ?? 'none') === 'none' && can(permissions.orderCancel) ? (
          <Button variant="outline" onClick={() => setCancelling(true)}>
            {t('detail.cancel')}
          </Button>
        ) : null}
      </div>
    </div>
  );
}

function CancelOrder({ id, rowVersion, onDone }: { id: string; rowVersion: number | string; onDone: () => void }) {
  const { t } = useTranslation('sales');
  const cancel = useCancelOrder();
  const [reason, setReason] = useState('');
  return (
    <FormShell
      error={cancel.error}
      disabled={cancel.isPending || reason.trim() === ''}
      onSubmit={() => cancel.mutate({ id, reason: reason.trim(), rowVersion }, { onSuccess: onDone })}
    >
      <TextField label={t('detail.cancelReason')} value={reason} onChange={setReason} required maxLength={500} />
    </FormShell>
  );
}

const invoicingStyle: Record<string, string> = {
  none: '',
  partial: 'border-amber-300 bg-amber-50 text-amber-800 dark:border-amber-700 dark:bg-amber-950 dark:text-amber-300',
  full: 'border-emerald-300 bg-emerald-50 text-emerald-800 dark:border-emerald-700 dark:bg-emerald-950 dark:text-emerald-300',
};

/** Cuánto se ha facturado de un pedido emitido; los demás documentos no lo llevan. */
function InvoicingBadge({ invoicing }: { invoicing: string | null | undefined }) {
  const { t } = useTranslation('sales');
  if (!invoicing) return null;
  return <Badge className={invoicingStyle[invoicing]}>{t(`invoicing.${invoicing}`)}</Badge>;
}
