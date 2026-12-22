import { useCallback, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { approvalsKey, fetchPurchaseApprovals, useDecidePurchaseApproval, type PurchaseApproval } from './api';
import { useFormat } from '@/shared/i18n/useFormat';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { Button } from '@/shared/ui/button';
import { DataTable } from '@/shared/ui/data-table/DataTable';
import type { DataTableColumn, DataTableQuery } from '@/shared/ui/data-table/types';
import { ErrorState } from '@/shared/ui/ErrorState';
import { Field } from '@/shared/ui/field';
import { NativeSelect } from '@/shared/ui/input';
import { Badge, PageHeader } from '@/shared/ui/misc';
import { toast } from '@/shared/ui/toast-store';

/** Órdenes de compra que esperan a quien puede aprobarlas: nunca quien las creó, y dentro de su límite de monto. */
export function PurchaseApprovalsPage() {
  const { t } = useTranslation('purchasing');
  usePageTitle(t('approvals.title'));
  const format = useFormat();
  const [status, setStatus] = useState('pending');
  const decide = useDecidePurchaseApproval();
  const fetchPage = useCallback((query: DataTableQuery, signal: AbortSignal) => fetchPurchaseApprovals(status, query, signal), [status]);

  const columns = useMemo<DataTableColumn<PurchaseApproval>[]>(() => {
    const order = (a: PurchaseApproval) => a.context?.documentNumber ?? t('list.draft');
    const amount = (a: PurchaseApproval) => format.money(a.requestedAmount, a.currency);
    const run = (a: PurchaseApproval, approve: boolean) =>
      decide.mutate(
        { id: a.id, approve, rowVersion: a.rowVersion },
        { onSuccess: () => toast({ variant: 'success', title: t(approve ? 'approvals.approved' : 'approvals.rejected') }) },
      );
    return [
      { id: 'supplier', header: t('list.supplier'), cell: (a) => a.context?.supplierName ?? '—', csv: (a) => a.context?.supplierName ?? '' },
      { id: 'order', header: t('approvals.order'), cell: order, csv: order },
      { id: 'amount', header: t('approvals.amount'), align: 'end', cell: amount, csv: (a) => String(a.requestedAmount) },
      { id: 'rules', header: t('approvals.rules'), cell: (a) => a.rules, csv: (a) => a.rules },
      { id: 'requestedBy', header: t('approvals.requestedBy'), cell: (a) => a.context?.requestedByName ?? '—', csv: (a) => a.context?.requestedByName ?? '' },
      { id: 'requestedAt', header: t('approvals.requestedAt'), cell: (a) => format.dateTime(a.requestedAt), csv: (a) => a.requestedAt },
      { id: 'status', header: t('list.status'), cell: (a) => <Badge>{t(`approvals.statuses.${a.status}`)}</Badge>, csv: (a) => a.status },
      {
        id: 'actions',
        header: t('list.actions'),
        cell: (a) =>
          a.status === 'pending' ? (
            <div className="flex gap-2">
              <Button size="sm" disabled={decide.isPending} aria-label={t('approvals.approveOne', { amount: amount(a), supplier: a.context?.supplierName ?? '' })}
                onClick={() => run(a, true)}>
                {t('approvals.approve')}
              </Button>
              <Button size="sm" variant="outline" disabled={decide.isPending}
                aria-label={t('approvals.rejectOne', { amount: amount(a), supplier: a.context?.supplierName ?? '' })} onClick={() => run(a, false)}>
                {t('approvals.reject')}
              </Button>
            </div>
          ) : null,
      },
    ];
  }, [t, format, decide]);

  return (
    <>
      <PageHeader title={t('approvals.title')} description={t('approvals.description')} />
      <div className="space-y-4">
        <div className="max-w-xs">
          <Field label={t('list.status')}>
            {(c) => (
              <NativeSelect {...c} value={status} onChange={(e) => setStatus(e.target.value)}>
                {['pending', 'approved', 'rejected'].map((s) => (
                  <option key={s} value={s}>
                    {t(`approvals.statuses.${s}`)}
                  </option>
                ))}
              </NativeSelect>
            )}
          </Field>
        </div>
        {decide.error ? <ErrorState error={decide.error} /> : null}
        <DataTable
          key={status}
          caption={t('approvals.title')}
          columns={columns}
          queryKey={[...approvalsKey, status]}
          fetchPage={fetchPage}
          getRowId={(a) => a.id}
          searchable={false}
          enableShortcuts={false}
        />
      </div>
    </>
  );
}
