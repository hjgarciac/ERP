import { Link } from '@tanstack/react-router';
import { FileInput, Plus } from 'lucide-react';
import { useCallback, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import {
  documentsKey,
  fetchPurchaseDocuments,
  permissions,
  useIssuePurchaseDocument,
  useRequestPurchaseApproval,
  type EntryKind,
  type PurchaseSummary,
} from './api';
import { ApiError } from '@/shared/api/problem';
import { usePermissions } from '@/shared/auth/me';
import { useFormat } from '@/shared/i18n/useFormat';
import { useActiveOrg } from '@/shared/layout/org';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { Button } from '@/shared/ui/button';
import { DataTable } from '@/shared/ui/data-table/DataTable';
import type { DataTableColumn, DataTableQuery } from '@/shared/ui/data-table/types';
import { ErrorState } from '@/shared/ui/ErrorState';
import { Badge, Card, PageHeader } from '@/shared/ui/misc';
import { toast } from '@/shared/ui/toast-store';

/** Órdenes de compra de la sucursal: borradores (por emitir o esperando aprobación) y emitidas. */
export const OrdersPage = () => <PurchaseDocumentsPage kind="orders" />;
/** Facturas de proveedor: contra recepciones o compra directa. */
export const InvoicesPage = () => <PurchaseDocumentsPage kind="invoices" />;

const createPermission = { orders: permissions.orderCreate, invoices: permissions.invoiceCreate } as const;

function PurchaseDocumentsPage({ kind }: { kind: EntryKind }) {
  const { t } = useTranslation('purchasing');
  usePageTitle(t(`list.${kind}.title`));
  const format = useFormat();
  const can = usePermissions();
  const canCreate = can(createPermission[kind]);
  const branchId = useActiveOrg()?.branch?.id;
  const issue = useIssuePurchaseDocument(kind);
  const requestApproval = useRequestPurchaseApproval();
  const [needsApproval, setNeedsApproval] = useState<PurchaseSummary | null>(null);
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
      { id: 'date', header: t('list.date'), cell: (d) => (d.documentDate ? format.date(d.documentDate) : '—'), csv: (d) => d.documentDate ?? '' },
      { id: 'status', header: t('list.status'), cell: (d) => <Badge>{t(`list.statuses.${d.status}`, { defaultValue: d.status })}</Badge>, csv: (d) => d.status },
      { id: 'total', header: t('list.total'), align: 'end', cell: (d) => format.money(d.total, d.currency), csv: (d) => String(d.total) },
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
          caption={t(`list.${kind}.title`)}
          columns={columns}
          queryKey={[...documentsKey(kind), branchId ?? null]}
          fetchPage={fetchPage}
          getRowId={(d) => d.id}
          searchable={false}
          exportFileName={kind === 'orders' ? 'ordenes-de-compra' : 'facturas-de-proveedor'}
        />
      </div>
    </>
  );
}
