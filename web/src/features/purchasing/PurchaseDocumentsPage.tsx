import { useQuery } from '@tanstack/react-query';
import { Link } from '@tanstack/react-router';
import { FileInput, Pencil, Plus } from 'lucide-react';
import { useCallback, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import {
  documentKey,
  documentsKey,
  fetchPurchaseDocument,
  fetchPurchaseDocuments,
  isEditableDraft,
  permissions,
  useIssuePurchaseDocument,
  useRequestPurchaseApproval,
  type EntryKind,
  type PurchaseSummary,
} from './api';
import { ApiError } from '@/shared/api/problem';
import { usePermissions } from '@/shared/auth/me';
import { useFormat } from '@/shared/i18n/useFormat';
import { useActiveOrg, useOrgReady } from '@/shared/layout/org';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { Button } from '@/shared/ui/button';
import { DataTable } from '@/shared/ui/data-table/DataTable';
import type { DataTableColumn, DataTableQuery } from '@/shared/ui/data-table/types';
import { ErrorState } from '@/shared/ui/ErrorState';
import { FormDialog } from '@/shared/ui/form-dialog';
import { Badge, Card, PageHeader, Spinner } from '@/shared/ui/misc';
import { toast } from '@/shared/ui/toast-store';

/** Órdenes de compra de la sucursal: borradores (por emitir o esperando aprobación) y emitidas. */
export const OrdersPage = () => <PurchaseDocumentsPage kind="orders" />;
/** Facturas de proveedor: contra recepciones o compra directa. */
export const InvoicesPage = () => <PurchaseDocumentsPage kind="invoices" />;

const createPermission = { orders: permissions.orderCreate, invoices: permissions.invoiceCreate } as const;
const editLink = { orders: '/purchasing/orders/$id/edit', invoices: '/purchasing/invoices/$id/edit' } as const;

function PurchaseDocumentsPage({ kind }: { kind: EntryKind }) {
  const { t } = useTranslation('purchasing');
  usePageTitle(t(`list.${kind}.title`));
  const format = useFormat();
  const can = usePermissions();
  const canCreate = can(createPermission[kind]);
  const branchId = useActiveOrg()?.branch?.id;
  const orgReady = useOrgReady();
  const issue = useIssuePurchaseDocument(kind);
  const requestApproval = useRequestPurchaseApproval();
  const [needsApproval, setNeedsApproval] = useState<PurchaseSummary | null>(null);
  const [open, setOpen] = useState<string | null>(null);
  const fetchPage = useCallback((query: DataTableQuery, signal: AbortSignal) => fetchPurchaseDocuments(kind, branchId, query, signal), [kind, branchId]);

  const columns = useMemo<DataTableColumn<PurchaseSummary>[]>(() => {
    const number = (d: PurchaseSummary) => d.number ?? t('list.draft');
    const run = (d: PurchaseSummary) => {
      setNeedsApproval(null);
      issue.mutate(
        { id: d.id, rowVersion: d.rowVersion },
        {
          onSuccess: (issued) => toast({ variant: 'success', title: t(`list.${kind}.issued`, { number: issued.header.number ?? '' }) }),
          onError: (error) => {
            if (error instanceof ApiError && error.code === 'purchasing.order.approval_required') setNeedsApproval(d);
          },
        },
      );
    };
    return [
      { id: 'number', header: t('list.number'), cell: number, csv: number },
      { id: 'supplier', header: t('list.supplier'), cell: (d) => d.supplierName ?? '—', csv: (d) => d.supplierName ?? '' },
      {
        id: 'quantity',
        header: t('list.quantity'),
        align: 'end',
        cell: (d) => (d.quantity == null ? '—' : format.quantity(d.quantity)),
        csv: (d) => (d.quantity == null ? '' : String(d.quantity)),
      },
      { id: 'total', header: t('list.total'), align: 'end', cell: (d) => format.money(d.total, d.currency), csv: (d) => String(d.total) },
      { id: 'date', header: t('list.date'), cell: (d) => (d.documentDate ? format.date(d.documentDate) : '—'), csv: (d) => d.documentDate ?? '' },
      { id: 'status', header: t('list.status'), cell: (d) => <Badge>{t(`list.statuses.${d.status}`, { defaultValue: d.status })}</Badge>, csv: (d) => d.status },
      {
        id: 'actions',
        header: t('list.actions'),
        cell: (d) =>
          d.status === 'draft' && canCreate ? (
            <Button size="sm" disabled={issue.isPending} aria-label={t('list.issueOne', { supplier: d.supplierName ?? '' })} onClick={() => run(d)}>
              {t('list.issue')}
            </Button>
          ) : null,
      },
    ];
  }, [t, format, kind, issue, canCreate]);

  const actions = canCreate ? (
    <div className="flex gap-2">
      {kind === 'orders' ? (
        <Button asChild>
          <Link to="/purchasing/orders/new">
            <Plus aria-hidden />
            {t('list.orders.new')}
          </Link>
        </Button>
      ) : (
        <>
          <Button asChild variant="outline">
            <Link to="/purchasing/invoices/from-receipts">
              <FileInput aria-hidden />
              {t('list.invoices.fromReceipts')}
            </Link>
          </Button>
          <Button asChild>
            <Link to="/purchasing/invoices/new">
              <Plus aria-hidden />
              {t('list.invoices.new')}
            </Link>
          </Button>
        </>
      )}
    </div>
  ) : undefined;

  return (
    <>
      <PageHeader title={t(`list.${kind}.title`)} description={t(`list.${kind}.description`)} actions={actions} />
      <div className="space-y-4">
        {issue.error ? <ErrorState error={issue.error} /> : null}
        {needsApproval ? (
          <Card className="flex flex-wrap items-center justify-between gap-3">
            <p className="text-sm">{t('entry.approvalHelp')}</p>
            <Button
              disabled={requestApproval.isPending}
              onClick={() =>
                requestApproval.mutate(
                  { orderId: needsApproval.id, note: null },
                  {
                    onSuccess: () => {
                      setNeedsApproval(null);
                      issue.reset();
                      toast({ variant: 'success', title: t('entry.approvalRequested') });
                    },
                  },
                )
              }
            >
              {t('entry.requestApproval')}
            </Button>
          </Card>
        ) : null}
        {requestApproval.error ? <ErrorState error={requestApproval.error} /> : null}
        <DataTable
          key={branchId ?? ''}
          waiting={!orgReady}
          caption={t(`list.${kind}.title`)}
          columns={columns}
          queryKey={[...documentsKey(kind), branchId ?? null]}
          fetchPage={fetchPage}
          getRowId={(d) => d.id}
          searchable={false}
          exportFileName={kind === 'orders' ? 'ordenes-de-compra' : 'facturas-de-proveedor'}
          onRowClick={(d) => setOpen(d.id)}
        />
      </div>
      <FormDialog
        open={open !== null}
        title={t(`detail.title.${kind}`)}
        description={t(`list.${kind}.description`)}
        onClose={() => setOpen(null)}
        wide
      >
        {open ? <PurchaseDetail kind={kind} id={open} onDone={() => setOpen(null)} /> : null}
      </FormDialog>
    </>
  );
}

/** La orden o factura con sus líneas, totales y aprobaciones; el borrador se edita, se emite o pide su aprobación desde aquí. */
function PurchaseDetail({ kind, id, onDone }: { kind: EntryKind; id: string; onDone: () => void }) {
  const { t } = useTranslation('purchasing');
  const format = useFormat();
  const can = usePermissions();
  const found = useQuery({ queryKey: documentKey(kind, id), queryFn: ({ signal }) => fetchPurchaseDocument(kind, id, signal) });
  const issue = useIssuePurchaseDocument(kind);
  const requestApproval = useRequestPurchaseApproval();
  if (found.isPending) return <Spinner label={t('common:table.loading')} />;
  if (found.isError) return <ErrorState error={found.error} onRetry={() => void found.refetch()} />;
  const doc = found.data;
  const { header } = doc;
  const money = (value: number | string) => format.money(value, header.currency);
  const isDraft = header.status === 'draft';
  const canCreate = can(createPermission[kind]);
  const needsApproval = issue.error instanceof ApiError && issue.error.code === 'purchasing.order.approval_required';
  const pendingOf = (lineId: string) => doc.pending?.find((p) => p.lineId === lineId);
  const done = (title: string) => () => {
    toast({ variant: 'success', title });
    onDone();
  };

  return (
    <div className="space-y-4">
      <p className="text-sm">
        <Badge>{t(`list.statuses.${header.status}`, { defaultValue: header.status })}</Badge> {header.number ?? t('list.draft')}
        {header.documentDate ? ` · ${format.date(header.documentDate)}` : null}
      </p>
      <dl className="grid gap-x-4 gap-y-1 text-sm sm:grid-cols-2">
        <div>
          <dt className="inline text-muted-foreground">{t('list.supplier')}: </dt>
          <dd className="inline">{header.supplierName ?? '—'}</dd>
        </div>
        {doc.supplierNumber ? (
          <div>
            <dt className="inline text-muted-foreground">{t('entry.supplierNumber')}: </dt>
            <dd className="inline">
              {doc.supplierNumber}
              {doc.supplierDate ? ` · ${format.date(doc.supplierDate)}` : ''}
            </dd>
          </div>
        ) : null}
        {doc.controlNumber ? (
          <div>
            <dt className="inline text-muted-foreground">{t('entry.controlNumber')}: </dt>
            <dd className="inline">{doc.controlNumber}</dd>
          </div>
        ) : null}
        {doc.notes ? (
          <div className="sm:col-span-2">
            <dt className="inline text-muted-foreground">{t('entry.notes')}: </dt>
            <dd className="inline">{doc.notes}</dd>
          </div>
        ) : null}
      </dl>
      <div className="overflow-x-auto">
        <table className="w-full text-sm">
          <caption className="sr-only">{t('entry.lines')}</caption>
          <thead className="border-b border-border text-left">
            <tr>
              <th scope="col" className="py-1 pr-2 font-medium">{t('entry.product')}</th>
              <th scope="col" className="py-1 pr-2 text-right font-medium">{t('entry.quantity')}</th>
              {doc.pending ? <th scope="col" className="py-1 pr-2 text-right font-medium">{t('detail.received')}</th> : null}
              <th scope="col" className="py-1 pr-2 text-right font-medium">{t('entry.unitPrice')}</th>
              <th scope="col" className="py-1 pr-2 text-right font-medium">{t('entry.discount')}</th>
              <th scope="col" className="py-1 pr-2 text-right font-medium">{t('detail.tax')}</th>
              <th scope="col" className="py-1 text-right font-medium">{t('list.total')}</th>
            </tr>
          </thead>
          <tbody>
            {doc.lines.map((line) => {
              const pending = pendingOf(line.id);
              return (
                <tr key={line.id} className="border-b border-border last:border-0">
                  <td className="py-1 pr-2">
                    {line.description}
                    {line.lotNumber ? (
                      <div className="text-xs text-muted-foreground">
                        {t('detail.lot', { lot: line.lotNumber, expires: line.expiresOn ? format.date(line.expiresOn) : '—' })}
                      </div>
                    ) : null}
                  </td>
                  <td className="py-1 pr-2 text-right tabular-nums">{`${format.quantity(line.quantity)} ${line.unit}`}</td>
                  {doc.pending ? (
                    <td className="py-1 pr-2 text-right tabular-nums">{pending ? format.quantity(pending.done) : '—'}</td>
                  ) : null}
                  <td className="py-1 pr-2 text-right tabular-nums">{money(line.unitPrice)}</td>
                  <td className="py-1 pr-2 text-right tabular-nums">{`${format.number(line.discountPercent)} %`}</td>
                  <td className="py-1 pr-2 text-right tabular-nums">{money(line.taxTotal)}</td>
                  <td className="py-1 text-right tabular-nums">{money(line.total)}</td>
                </tr>
              );
            })}
          </tbody>
        </table>
      </div>
      <dl className="ml-auto grid max-w-xs grid-cols-2 gap-x-4 gap-y-1 text-sm">
        <dt className="text-muted-foreground">{t('detail.subtotal')}</dt>
        <dd className="text-right tabular-nums">{money(header.subtotal)}</dd>
        {Number(header.discountTotal) !== 0 ? (
          <>
            <dt className="text-muted-foreground">{t('detail.discount')}</dt>
            <dd className="text-right tabular-nums">{money(header.discountTotal)}</dd>
          </>
        ) : null}
        {doc.taxes.map((tax) => (
          <div key={`${tax.taxCode}-${tax.rate}`} className="contents">
            <dt className="text-muted-foreground">{`${tax.taxCode} ${format.number(tax.rate)} %`}</dt>
            <dd className="text-right tabular-nums">{money(tax.amount)}</dd>
          </div>
        ))}
        <dt className="font-medium">{t('list.total')}</dt>
        <dd className="text-right font-medium tabular-nums">{money(header.total)}</dd>
      </dl>
      {doc.approvals.length > 0 ? (
        <div className="space-y-1 text-sm">
          <h3 className="font-medium">{t('detail.approvals')}</h3>
          <ul className="space-y-1">
            {doc.approvals.map((a) => (
              <li key={a.id}>
                <Badge>{t(`approvals.statuses.${a.status}`)}</Badge>{' '}
                {t('detail.approvalLine', { amount: format.money(a.requestedAmount, a.currency), date: format.dateTime(a.requestedAt) })}
              </li>
            ))}
          </ul>
        </div>
      ) : null}
      {issue.error ? <ErrorState error={issue.error} /> : null}
      {requestApproval.error ? <ErrorState error={requestApproval.error} /> : null}
      {isDraft && canCreate ? (
        <div className="flex flex-wrap justify-end gap-2">
          {isEditableDraft(doc) ? (
            <Button variant="outline" asChild>
              <Link to={editLink[kind]} params={{ id }}>
                <Pencil aria-hidden />
                {t('detail.edit')}
              </Link>
            </Button>
          ) : null}
          {needsApproval ? (
            <Button
              disabled={requestApproval.isPending}
              onClick={() => requestApproval.mutate({ orderId: id, note: null }, { onSuccess: done(t('entry.approvalRequested')) })}
            >
              {t('entry.requestApproval')}
            </Button>
          ) : (
            <Button
              disabled={issue.isPending}
              onClick={() =>
                issue.mutate(
                  { id, rowVersion: header.rowVersion },
                  { onSuccess: (issued) => done(t(`list.${kind}.issued`, { number: issued.header.number ?? '' }))() },
                )
              }
            >
              {t('list.issue')}
            </Button>
          )}
        </div>
      ) : null}
    </div>
  );
}
