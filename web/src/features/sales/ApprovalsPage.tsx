import { useCallback, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { approvalsKey, fetchApprovals, permissions, useDecideApproval, type Approval, type ApprovalKind } from './api';
import { usePermissions } from '@/shared/auth/me';
import { useFormat } from '@/shared/i18n/useFormat';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { Button } from '@/shared/ui/button';
import { DataTable } from '@/shared/ui/data-table/DataTable';
import type { DataTableColumn, DataTableQuery } from '@/shared/ui/data-table/types';
import { ErrorState } from '@/shared/ui/ErrorState';
import { Field } from '@/shared/ui/field';
import { NativeSelect } from '@/shared/ui/input';
import { Badge, PageHeader } from '@/shared/ui/misc';
import { Tabs, TabsContent, TabsList, TabsTrigger } from '@/shared/ui/tabs';
import { toast } from '@/shared/ui/toast-store';

/** Descuentos y créditos que esperan a quien puede autorizarlos (nunca quien los pidió). */
export function ApprovalsPage() {
  const { t } = useTranslation('sales');
  usePageTitle(t('approvals.title'));
  const can = usePermissions();
  const kinds = (['discount', 'credit'] as const).filter((k) => can(k === 'discount' ? permissions.discountApprove : permissions.creditApprove));
  return (
    <>
      <PageHeader title={t('approvals.title')} description={t('approvals.description')} />
      <Tabs defaultValue={kinds[0]}>
        <TabsList>
          {kinds.map((kind) => (
            <TabsTrigger key={kind} value={kind}>
              {t(`approvals.kinds.${kind}`)}
            </TabsTrigger>
          ))}
        </TabsList>
        {kinds.map((kind) => (
          <TabsContent key={kind} value={kind} className="pt-4">
            <ApprovalList kind={kind} />
          </TabsContent>
        ))}
      </Tabs>
    </>
  );
}

function ApprovalList({ kind }: { kind: ApprovalKind }) {
  const { t } = useTranslation('sales');
  const format = useFormat();
  const [status, setStatus] = useState('pending');
  const decide = useDecideApproval(kind);
  const fetchPage = useCallback((query: DataTableQuery, signal: AbortSignal) => fetchApprovals(kind, status, query, signal), [kind, status]);

  const columns = useMemo<DataTableColumn<Approval>[]>(() => {
    const value = (a: Approval) =>
      kind === 'discount' ? `${format.number(a.requestedValue)} %` : format.money(a.requestedValue, a.currency ?? '');
    // «Factura PRB-4»; el borrador aún no tiene número.
    const documentName = (a: Approval) => {
      if (!a.context) return '—';
      const type = t(`approvals.documentTypes.${a.context.documentType.replace('sales.', '')}`);
      return `${type} ${a.context.documentNumber ?? t('approvals.draft')}`;
    };
    const run = (a: Approval, approve: boolean) =>
      decide.mutate(
        { id: a.id, approve, rowVersion: a.rowVersion },
        { onSuccess: () => toast({ variant: 'success', title: t(approve ? 'approvals.approved' : 'approvals.rejected') }) },
      );
    return [
      {
        id: 'document',
        header: t('approvals.document'),
        cell: (a) => documentName(a),
        csv: (a) => documentName(a),
      },
      { id: 'customer', header: t('approvals.customer'), cell: (a) => a.context?.partyName ?? '—', csv: (a) => a.context?.partyName ?? '' },
      {
        id: 'total',
        header: t('approvals.total'),
        align: 'end',
        cell: (a) => (a.context ? format.money(a.context.documentTotal, a.context.documentCurrency) : '—'),
        csv: (a) => (a.context ? String(a.context.documentTotal) : ''),
      },
      { id: 'requestedAt', header: t('approvals.requestedAt'), cell: (a) => format.dateTime(a.requestedAt), csv: (a) => a.requestedAt },
      {
        id: 'requestedBy',
        header: t('approvals.requestedBy'),
        cell: (a) => a.context?.requestedByName ?? '—',
        csv: (a) => a.context?.requestedByName ?? '',
      },
      { id: 'value', header: t('approvals.value'), align: 'end', cell: value, csv: (a) => String(a.requestedValue) },
      { id: 'note', header: t('approvals.note'), cell: (a) => a.note ?? '—', csv: (a) => a.note ?? '' },
      { id: 'status', header: t('list.status'), cell: (a) => <Badge>{t(`approvals.statuses.${a.status}`)}</Badge> },
      {
        id: 'actions',
        header: t('list.actions'),
        cell: (a) =>
          a.status === 'pending' ? (
            <div className="flex gap-2">
              <Button size="sm" disabled={decide.isPending} aria-label={t('approvals.approveOne', { value: value(a), document: documentName(a) })} onClick={() => run(a, true)}>
                {t('approvals.approve')}
              </Button>
              <Button size="sm" variant="outline" disabled={decide.isPending} aria-label={t('approvals.rejectOne', { value: value(a), document: documentName(a) })} onClick={() => run(a, false)}>
                {t('approvals.reject')}
              </Button>
            </div>
          ) : null,
      },
    ];
  }, [kind, t, format, decide]);

  return (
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
        caption={t(`approvals.kinds.${kind}`)}
        columns={columns}
        queryKey={[...approvalsKey(kind), status]}
        fetchPage={fetchPage}
        getRowId={(a) => a.id}
        searchable={false}
        enableShortcuts={false}
      />
    </div>
  );
}
