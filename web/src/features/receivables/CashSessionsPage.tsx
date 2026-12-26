import { useQuery } from '@tanstack/react-query';
import { useCallback, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { permissions } from './api';
import { fetchSession, fetchSessions, sessionsKey, sessionStatuses, useReviewSession, type CashSession, type CashSessionSummary } from './cash';
import { CashSessionDetail, SessionStatus } from './CashSessionDetail';
import { useMe, usePermissions } from '@/shared/auth/me';
import { useFormat } from '@/shared/i18n/useFormat';
import { useActiveOrg, useOrgReady } from '@/shared/layout/org';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { DataTable } from '@/shared/ui/data-table/DataTable';
import type { DataTableColumn, DataTableQuery } from '@/shared/ui/data-table/types';
import { ErrorState } from '@/shared/ui/ErrorState';
import { FormDialog, FormShell, TextField } from '@/shared/ui/form-dialog';
import { PageHeader, Spinner } from '@/shared/ui/misc';
import { toast } from '@/shared/ui/toast-store';

/** Los turnos de todos los cajeros de la sucursal, con su arqueo y la revisión de las diferencias. */
export function CashSessionsPage() {
  const { t } = useTranslation('receivables');
  usePageTitle(t('cash.sessions.title'));
  const format = useFormat();
  const branchId = useActiveOrg()?.branch?.id;
  const orgReady = useOrgReady();
  const [open, setOpen] = useState<string | null>(null);
  const fetchPage = useCallback((query: DataTableQuery, signal: AbortSignal) => fetchSessions(branchId, query, signal), [branchId]);
  const columns = useMemo<DataTableColumn<CashSessionSummary>[]>(
    () => [
      {
        id: 'register',
        header: t('cash.register'),
        cell: (s) => (
          <button type="button" className="text-primary underline-offset-4 hover:underline" onClick={() => setOpen(s.id)}>
            {`${s.registerCode} · ${s.registerName}`}
          </button>
        ),
        csv: (s) => s.registerCode,
      },
      { id: 'cashier', header: t('cash.cashier'), cell: (s) => s.cashierName ?? '—', csv: (s) => s.cashierName ?? '' },
      { id: 'openedAt', header: t('cash.openedAt'), cell: (s) => format.dateTime(s.openedAt), csv: (s) => s.openedAt },
      { id: 'closedAt', header: t('cash.closedAt'), cell: (s) => (s.closedAt ? format.dateTime(s.closedAt) : '—'), csv: (s) => s.closedAt ?? '' },
      {
        id: 'status',
        header: t('cash.statusLabel'),
        cell: (s) => <SessionStatus status={s.status} />,
        csv: (s) => t(`cash.status.${s.status}`),
        filter: { type: 'select', options: sessionStatuses.map((value) => ({ value, label: t(`cash.status.${value}`) })) },
      },
    ],
    [t, format],
  );
  return (
    <>
      <PageHeader title={t('cash.sessions.title')} description={t('cash.sessions.description')} />
      <DataTable
        key={branchId ?? ''}
        waiting={!orgReady}
        caption={t('cash.sessions.title')}
        columns={columns}
        queryKey={[...sessionsKey, branchId ?? null]}
        fetchPage={fetchPage}
        getRowId={(s) => s.id}
        searchable={false}
        exportFileName={t('cash.sessions.exportFileName')}
        onRowClick={(s) => setOpen(s.id)}
      />
      <FormDialog open={open !== null} title={t('cash.sessions.detail')} description={t('cash.sessions.detailDescription')} onClose={() => setOpen(null)} wide>
        {open ? <SessionDialog id={open} onDone={() => setOpen(null)} /> : null}
      </FormDialog>
    </>
  );
}

function SessionDialog({ id, onDone }: { id: string; onDone: () => void }) {
  const { t } = useTranslation('receivables');
  const canReview = usePermissions()(permissions.cashSessionReview);
  const userId = useMe().data?.userId;
  const found = useQuery({ queryKey: [...sessionsKey, 'detail', id], queryFn: ({ signal }) => fetchSession(id, signal) });
  if (found.isPending) return <Spinner label={t('common:table.loading')} />;
  if (found.isError) return <ErrorState error={found.error} onRetry={() => void found.refetch()} />;
  const { session } = found.data;
  const pending = session.status === 'pending_review' && canReview;
  return (
    <div className="space-y-5">
      <CashSessionDetail detail={found.data} />
      {pending && session.cashierId === userId ? <p className="text-sm text-muted-foreground">{t('cash.sessions.own')}</p> : null}
      {pending && session.cashierId !== userId ? <ReviewForm detail={found.data} onDone={onDone} /> : null}
    </div>
  );
}

/** Deja la conclusión: el conteo no cambia. */
function ReviewForm({ detail, onDone }: { detail: CashSession; onDone: () => void }) {
  const { t } = useTranslation('receivables');
  const review = useReviewSession(detail.session.id);
  const [note, setNote] = useState('');
  return (
    <section className="border-t border-border pt-4">
      <h3 className="mb-3 text-sm font-medium">{t('cash.sessions.review')}</h3>
      <FormShell
        error={review.error}
        disabled={review.isPending || !note.trim()}
        submitLabel={t('cash.sessions.submitReview')}
        onSubmit={() =>
          review.mutate(
            { note: note.trim() },
            {
              onSuccess: () => {
                toast({ variant: 'success', title: t('cash.sessions.reviewed') });
                onDone();
              },
            },
          )
        }
      >
        <TextField label={t('cash.sessions.conclusion')} help={t('cash.sessions.conclusionHelp')} required maxLength={500} value={note} onChange={setNote} />
      </FormShell>
    </section>
  );
}
