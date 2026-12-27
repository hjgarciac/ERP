import { useQuery } from '@tanstack/react-query';
import { Link, useNavigate, useSearch } from '@tanstack/react-router';
import { Ban, Eye, FileMinus, FilePlus, HandCoins, PackageOpen, Pencil, Plus, ShoppingBasket, Zap } from 'lucide-react';
import { useCallback, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import {
  createPermission,
  customerChoices,
  customerLabel,
  documentsKey,
  fetchSalesDocument,
  fetchSalesDocuments,
  isEditableDraft,
  permissions,
  useCancelOrder,
  useConvertQuote,
  useInvoiceOrder,
  useIssueSalesDocument,
  voidPermission,
  type SalesDocument,
  type SalesKind,
  toSalesListSearch,
  type SalesListSearch,
  type SalesSummary,
} from './api';
import { CreditNoteForm, DebitNoteForm, ReturnForm, VoidForm } from './CorrectionForms';
import { Totals } from './QuickInvoicePage';
import { useDebts } from './useDebts';
import { DocumentTransmission } from '@/features/fiscal/FiscalStatus';
import { useWarehouses } from '@/features/inventory/api';
import { permissions as receivablesPermissions, type OpenItem } from '@/features/receivables/api';
import { usePermissions } from '@/shared/auth/me';
import { useFormat } from '@/shared/i18n/useFormat';
import { useActiveOrg, useOrgReady } from '@/shared/layout/org';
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
  'pos-tickets': ['draft', 'issued', 'voided'],
  'credit-notes': ['draft', 'issued', 'voided'],
  'debit-notes': ['draft', 'issued', 'voided'],
  returns: ['draft', 'issued'],
};

export const QuotesPage = () => <SalesDocumentsPage kind="quotes" />;
export const OrdersPage = () => <SalesDocumentsPage kind="orders" />;
export const InvoicesPage = () => <SalesDocumentsPage kind="invoices" />;
export const PosTicketsPage = () => <SalesDocumentsPage kind="pos-tickets" />;
export const CreditNotesPage = () => <SalesDocumentsPage kind="credit-notes" />;
export const DebitNotesPage = () => <SalesDocumentsPage kind="debit-notes" />;
export const ReturnsPage = () => <SalesDocumentsPage kind="returns" />;

/** Los que dejan una deuda del cliente en cartera. */
const debtKinds: readonly SalesKind[] = ['invoices', 'pos-tickets', 'debit-notes'];

/** Documentos de venta de la sucursal activa, con su detalle y lo que se puede hacer con cada uno. */
function SalesDocumentsPage({ kind }: { kind: SalesKind }) {
  const { t } = useTranslation('sales');
  usePageTitle(t(`${kind}.title`));
  const format = useFormat();
  const can = usePermissions();
  const branchId = useActiveOrg()?.branch?.id;
  const orgReady = useOrgReady();
  const [open, setOpen] = useState<string | null>(null);
  const [action, setAction] = useState<Action | null>(null);
  // De la página a la vista, cuáles faltan por cobrar: se pregunta una vez por página.
  const [issuedIds, setIssuedIds] = useState<string[]>([]);
  const debts = useDebts(issuedIds, debtKinds.includes(kind) && can(receivablesPermissions.receiptCreate));
  const show = (id: string | null) => {
    setAction(null);
    setOpen(id);
  };
  // Los filtros viven en la dirección: sobreviven a recargar y se pueden compartir.
  // Sin "strict" llega la dirección tal cual: se valida igual que en la ruta.
  const search: SalesListSearch = toSalesListSearch(useSearch({ strict: false }));
  const navigate = useNavigate();
  const saveFilters = useCallback(
    (filters: Record<string, string>) => void navigate({ to: '.', search: filters, replace: true }),
    [navigate],
  );
  const fetchPage = useCallback((query: DataTableQuery, signal: AbortSignal) => fetchSalesDocuments(kind, branchId, query, signal), [kind, branchId]);

  const columns = useMemo<DataTableColumn<SalesSummary>[]>(
    () => [
      {
        id: 'number',
        header: t('list.number'),
        cell: (d) => d.number ?? t('list.draft'),
        csv: (d) => d.number ?? '',
        filter: { type: 'text', placeholder: t('list.numberPlaceholder') },
      },
      {
        id: 'date',
        header: t('list.date'),
        cell: (d) => (d.documentDate ? format.date(d.documentDate) : '—'),
        csv: (d) => d.documentDate ?? '',
        filter: { type: 'dateRange' },
      },
      {
        id: 'customer',
        header: t('list.customer'),
        cell: (d) =>
          d.customerName ? (
            <span className="block max-w-56">
              <span className="block truncate">{d.customerName}</span>
              {d.customerIdNumber ? <span className="block text-xs text-muted-foreground">{d.customerIdNumber}</span> : null}
            </span>
          ) : (
            '—'
          ),
        csv: (d) => (d.customerName ? customerLabel(d.customerName, d.customerIdNumber) : ''),
        filter: { type: 'choice', source: customerChoices },
      },
      {
        id: 'status',
        header: t('list.status'),
        cell: (d) => (
          <span className="inline-flex items-center gap-1">
            <StatusBadge status={d.status} />
            <InvoicingBadge invoicing={d.invoicing} />
            {/* Aquí y no en «Acciones»: en una pantalla angosta esa columna queda fuera de la vista. */}
            <CollectLink debt={debts.get(d.id)} variant="outline" />
          </span>
        ),
        csv: (d) => [t(`status.${d.status}`), ...(d.invoicing ? [t(`invoicing.${d.invoicing}`)] : [])].join(' · '),
        filter: { type: 'select', options: statuses[kind].map((s) => ({ value: s, label: t(`status.${s}`) })) },
      },
      ...(kind === 'invoices'
        ? [
            {
              id: 'due',
              header: t('list.dueDate'),
              cell: (d: SalesSummary) => (d.dueDate ? format.date(d.dueDate) : '—'),
              csv: (d: SalesSummary) => d.dueDate ?? '',
            },
          ]
        : []),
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
          <Button variant="ghost" size="sm" aria-label={t('list.open', { number: d.number ?? t('list.draft') })} onClick={() => show(d.id)}>
            <Eye aria-hidden />
            {t('list.see')}
          </Button>
        ),
      },
    ],
    [t, format, kind, debts],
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
          ) : kind === 'pos-tickets' && can(permissions.posTicketCreate) ? (
            <Button asChild>
              <Link to="/sales/pos">
                <ShoppingBasket aria-hidden />
                {t('entry.pos-tickets.title')}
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
        waiting={!orgReady}
        caption={t(`${kind}.title`)}
        columns={columns}
        queryKey={[...documentsKey(kind), branchId ?? null]}
        fetchPage={fetchPage}
        getRowId={(d) => d.id}
        searchable={false}
        exportFileName={t(`${kind}.title`)}
        initialFilters={search}
        onFiltersChange={saveFilters}
        onPage={(page) => setIssuedIds(page.items.filter((d) => d.status === 'issued').map((d) => d.id))}
        onRowClick={(d) => show(d.id)}
      />
      <FormDialog
        open={open !== null}
        title={action ? t(`corrections.titles.${action}`) : t(`detail.title.${kind}`)}
        description={action ? t(`corrections.descriptions.${action}`) : t(`${kind}.description`)}
        onClose={() => show(null)}
        wide={kind === 'invoices' || kind === 'pos-tickets' || kind === 'credit-notes' || action === 'credit' || action === 'debit'}
      >
        {open ? <DocumentDetail kind={kind} id={open} action={action} onAction={setAction} onDone={() => show(null)} /> : null}
      </FormDialog>
    </>
  );
}

const editLink: Partial<
  Record<SalesKind, '/sales/quotes/$id/edit' | '/sales/orders/$id/edit' | '/sales/invoices/$id/edit' | '/sales/pos-tickets/$id/edit'>
> = {
  quotes: '/sales/quotes/$id/edit',
  orders: '/sales/orders/$id/edit',
  invoices: '/sales/invoices/$id/edit',
  'pos-tickets': '/sales/pos-tickets/$id/edit',
};

/** Lo que el detalle muestra en lugar del documento: un formulario que actúa sobre él. */
type Action = 'cancel' | 'credit' | 'debit' | 'return' | 'void';

/** Al crear una nota o devolución desde el detalle: el aviso dice qué número quedó. */
const createdTitle: Record<'credit' | 'debit' | 'return', string> = {
  credit: 'corrections.creditNote.created',
  debit: 'corrections.debitNote.created',
  return: 'corrections.return.created',
};

/** Si la nota crédito lleva mercancía que el almacén debe recibir (no solo servicios o ajustes sin mercancía). */
const expectsGoods = (document: SalesDocument) => document.lines.some((l) => l.disposition && l.disposition !== 'none');

/** Los que un país puede exigir transmitir; si no lo exige, el detalle no muestra nada de más. */
const electronicKinds: readonly SalesKind[] = ['invoices', 'pos-tickets', 'credit-notes', 'debit-notes'];

/** Abre el recibo de caja con la factura ya marcada y su saldo; sin deuda o sin permiso de cobrar no muestra nada. */
function CollectLink({ debt, variant }: { debt: OpenItem | undefined; variant?: 'outline' }) {
  const { t } = useTranslation('sales');
  const can = usePermissions();
  if (!debt || !can(receivablesPermissions.receiptCreate)) return null;
  return (
    <Button size={variant ? 'sm' : undefined} variant={variant} asChild>
      <Link to="/receivables/receipts/new" search={{ item: debt.id }} aria-label={t('list.collectOf', { number: debt.number ?? '' })}>
        <HandCoins aria-hidden />
        {t('list.collect')}
      </Link>
    </Button>
  );
}

function DocumentDetail({
  kind,
  id,
  action,
  onAction: setAction,
  onDone,
}: {
  kind: SalesKind;
  id: string;
  /** Formulario abierto sobre el documento; el diálogo lo usa de título. */
  action: Action | null;
  onAction: (action: Action) => void;
  onDone: () => void;
}) {
  const { t } = useTranslation('sales');
  const format = useFormat();
  const can = usePermissions();
  const document = useQuery({ queryKey: [...documentsKey(kind), 'detail', id], queryFn: ({ signal }) => fetchSalesDocument(kind, id, signal) });
  const issue = useIssueSalesDocument(kind);
  const convert = useConvertQuote();
  const invoice = useInvoiceOrder();
  const warehouses = useWarehouses();
  const issuedIds = document.data?.header.status === 'issued' ? [id] : [];
  const debt = useDebts(issuedIds, debtKinds.includes(kind)).get(id);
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
  const created = (which: 'credit' | 'debit' | 'return') => (document: SalesDocument) =>
    done(t(createdTitle[which], { number: document.header.number ?? t('list.draft') }))();
  const issued = header.status === 'issued';
  const voidBy = voidPermission[kind];
  const editTo = editLink[kind];

  if (action === 'cancel') return <CancelOrder id={id} rowVersion={header.rowVersion} onDone={done(t('detail.cancelled'))} />;
  if (action === 'credit') return <CreditNoteForm invoice={doc} onDone={created('credit')} />;
  if (action === 'debit') return <DebitNoteForm invoice={doc} onDone={created('debit')} />;
  if (action === 'return') return <ReturnForm note={doc} onDone={created('return')} />;
  if (action === 'void') return <VoidForm kind={kind} id={id} rowVersion={header.rowVersion} onDone={done(t('corrections.void.done'))} />;
  return (
    <div className="space-y-4">
      <p className="text-sm">
        <StatusBadge status={header.status} /> <InvoicingBadge invoicing={header.invoicing} /> {header.number ?? t('list.draft')}
        {doc.validUntil ? ` · ${t('detail.validUntil', { date: format.date(doc.validUntil) })}` : null}
        {kind === 'returns' ? null : ` · ${t(`payment.${doc.paymentKind}`)}`}
        {header.dueDate ? ` · ${t('detail.dueDate', { date: format.date(header.dueDate) })}` : null}
      </p>
      {header.customerName ? (
        <p className="text-sm">
          <span className="text-muted-foreground">{t('detail.customer')}</span> {customerLabel(header.customerName, header.customerIdNumber)}
        </p>
      ) : null}
      {doc.salespersonName ? (
        <p className="text-sm">
          <span className="text-muted-foreground">{t('detail.salesperson')}</span> {doc.salespersonName}
        </p>
      ) : null}
      {doc.correction?.invoiceNumber ? (
        <p className="text-sm">{t(kind === 'returns' ? 'corrections.returnOf' : 'corrections.correctsInvoice', { number: doc.correction.invoiceNumber })}</p>
      ) : null}
      {doc.correction ? <p className="text-sm">{t('corrections.reasonIs', { reason: doc.correction.reason })}</p> : null}
      {header.status === 'voided' && doc.statusReason ? (
        <p className="text-sm text-muted-foreground">{t('corrections.void.reasonIs', { reason: doc.statusReason })}</p>
      ) : null}
      {warehouseNames.length > 0 ? (
        <p className="text-sm text-muted-foreground">
          {t('detail.warehouse', { count: warehouseNames.length, names: warehouseNames.join(', ') })}
        </p>
      ) : null}
      {electronicKinds.includes(kind) && header.status !== 'draft' ? <DocumentTransmission documentId={id} /> : null}
      <table className="w-full text-sm">
        <caption className="sr-only">{t('quick.lines')}</caption>
        <thead className="border-b border-border text-left">
          <tr>
            <th scope="col" className="py-1 pr-2 font-medium">{t('quick.product')}</th>
            <th scope="col" className="py-1 pr-2 text-right font-medium">{t('quick.quantity')}</th>
            {doc.pending ? <th scope="col" className="py-1 pr-2 text-right font-medium">{t('detail.pending')}</th> : null}
            {kind === 'credit-notes' ? <th scope="col" className="py-1 pr-2 font-medium">{t('corrections.disposition.label')}</th> : null}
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
              {kind === 'credit-notes' ? (
                <td className="py-1 pr-2">{line.disposition ? t(`corrections.disposition.${line.disposition}`) : '—'}</td>
              ) : null}
              <td className="py-1 text-right tabular-nums">{format.money(line.total, header.currency)}</td>
            </tr>
          ))}
        </tbody>
      </table>
      <Totals calculation={doc} loading={false} />
      {debt ? <p className="text-right text-sm font-medium">{t('detail.owed', { amount: format.money(debt.balance, debt.currency) })}</p> : null}
      {error ? <ErrorState error={error} /> : null}
      <div className="flex flex-wrap justify-end gap-2">
        <CollectLink debt={debt} />
        {/* Solo el borrador se edita (emitido es inmutable y se corrige con otro documento), y no si sus líneas vienen de otro. */}
        {editTo && isEditableDraft(doc) && can(createPermission[kind]) ? (
          <Button variant="outline" asChild>
            <Link to={editTo} params={{ id }}>
              <Pencil aria-hidden />
              {t('detail.edit')}
            </Link>
          </Button>
        ) : null}
        {header.status === 'draft' && can(createPermission[kind]) ? (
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
          <Button variant="outline" onClick={() => setAction('cancel')}>
            {t('detail.cancel')}
          </Button>
        ) : null}
        {/* Correcciones de una factura emitida: devolver (nota crédito) o cobrar más (nota débito). */}
        {kind === 'invoices' && issued && can(permissions.creditNoteCreate) ? (
          <Button variant="outline" onClick={() => setAction('credit')}>
            <FileMinus aria-hidden />
            {t('corrections.creditNote.new')}
          </Button>
        ) : null}
        {kind === 'invoices' && issued && can(permissions.debitNoteCreate) ? (
          <Button variant="outline" onClick={() => setAction('debit')}>
            <FilePlus aria-hidden />
            {t('corrections.debitNote.new')}
          </Button>
        ) : null}
        {kind === 'credit-notes' && issued && expectsGoods(doc) && can(permissions.returnCreate) ? (
          <Button variant="outline" onClick={() => setAction('return')}>
            <PackageOpen aria-hidden />
            {t('corrections.return.new')}
          </Button>
        ) : null}
        {issued && voidBy && can(voidBy) ? (
          <Button variant="outline" onClick={() => setAction('void')}>
            <Ban aria-hidden />
            {t('corrections.void.action')}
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

/** El color acompaña al texto del estado (nunca lo reemplaza): borrador gris, emitido azul, anulado o cancelado rojo. */
const statusStyle: Record<string, string> = {
  draft: 'border-dashed text-muted-foreground',
  issued: 'border-sky-300 bg-sky-50 text-sky-800 dark:border-sky-700 dark:bg-sky-950 dark:text-sky-300',
  voided: 'border-red-300 bg-red-50 text-red-800 dark:border-red-700 dark:bg-red-950 dark:text-red-300',
  cancelled: 'border-red-300 bg-red-50 text-red-800 dark:border-red-700 dark:bg-red-950 dark:text-red-300',
};

function StatusBadge({ status }: { status: string }) {
  const { t } = useTranslation('sales');
  return <Badge className={statusStyle[status]}>{t(`status.${status}`)}</Badge>;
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
