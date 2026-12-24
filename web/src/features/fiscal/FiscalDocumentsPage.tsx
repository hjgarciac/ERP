import { useSearch } from '@tanstack/react-router';
import { Download, RotateCw } from 'lucide-react';
import { useCallback, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import {
  contentPath,
  documentsKey,
  environments,
  fetchFiscalDocuments,
  INBOX_REFRESH_MS,
  permissions,
  statuses,
  useFiscalDocument,
  useResend,
  useUsedProviders,
  type FiscalDocument,
  type FiscalRound,
} from './api';
import { FiscalReason, FiscalStatusBadge, SimulatedMark } from './FiscalStatus';
import { downloadFile } from '@/features/data-transfer/api';
import { notifyError } from '@/shared/api/queryClient';
import { usePermissions } from '@/shared/auth/me';
import { useFormat } from '@/shared/i18n/useFormat';
import { useActiveOrg, useOrgContext } from '@/shared/layout/org';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { Button } from '@/shared/ui/button';
import { DataTable } from '@/shared/ui/data-table/DataTable';
import type { DataTableColumn, DataTableQuery } from '@/shared/ui/data-table/types';
import { ErrorState } from '@/shared/ui/ErrorState';
import { FormDialog } from '@/shared/ui/form-dialog';
import { Card, PageHeader, Spinner } from '@/shared/ui/misc';
import { toast } from '@/shared/ui/toast-store';

/** Bandeja fiscal: qué pasó con cada documento que hay que transmitir, y reenviar lo que no pasó. */
export function FiscalDocumentsPage() {
  const { t } = useTranslation('fiscal');
  const format = useFormat();
  const search = useSearch({ from: '/app/fiscal/documents' });
  const companyId = useActiveOrg()?.company.id;
  const branches = useOrgContext().data?.branches;
  const providers = useUsedProviders().data;
  const [open, setOpen] = useState<string | null>(null);
  const fetchPage = useCallback((query: DataTableQuery, signal: AbortSignal) => fetchFiscalDocuments(companyId, query, signal), [companyId]);
  usePageTitle(t('documents.title'));

  const columns = useMemo<DataTableColumn<FiscalDocument>[]>(() => {
    const type = (d: FiscalDocument) => t(`organization:documentTypes.${d.documentType}`, { defaultValue: d.documentType });
    const branch = (d: FiscalDocument) => branches?.find((b) => b.id === d.branchId)?.name ?? '—';
    const status = (code: string) => t(`status.${code}`, { defaultValue: code });
    const environment = (d: FiscalDocument) => (d.environment ? t(`environments.${d.environment}`, { defaultValue: d.environment }) : '—');
    return [
      {
        id: 'number',
        header: t('documents.number'),
        cell: (d) => (
          <button type="button" className="text-primary underline-offset-4 hover:underline" onClick={() => setOpen(d.id)}>
            {d.number ?? '—'}
          </button>
        ),
        csv: (d) => d.number ?? '',
        filter: { type: 'text' },
      },
      { id: 'type', header: t('documents.type'), cell: type, csv: type },
      { id: 'branch', header: t('documents.branch'), cell: branch, csv: branch },
      { id: 'issuedAt', header: t('documents.issuedAt'), cell: (d) => format.dateTime(d.issuedAt), csv: (d) => d.issuedAt },
      {
        id: 'status',
        header: t('documents.status'),
        cell: (d) => (
          <span className="flex flex-wrap gap-1">
            <FiscalStatusBadge status={d.status} inContingency={d.inContingency} />
            {d.simulated ? <SimulatedMark /> : null}
          </span>
        ),
        csv: (d) => `${status(d.status)}${d.simulated ? ` - ${t('simulated')}` : ''}`,
        filter: { type: 'select', options: statuses.map((value) => ({ value, label: status(value) })) },
      },
      { id: 'reason', header: t('documents.reason'), cell: (d) => <FiscalReason document={d} />, csv: (d) => [d.errorText ?? d.errorCode, ...d.messages].filter(Boolean).join(' ') },
      {
        id: 'provider',
        header: t('documents.provider'),
        cell: (d) => d.providerName ?? '—',
        csv: (d) => d.providerName ?? '',
        ...(providers && providers.length > 0
          ? { filter: { type: 'select' as const, options: providers.map((p) => ({ value: p.value, label: p.name })) } }
          : {}),
      },
      {
        id: 'environment',
        header: t('documents.environment'),
        cell: environment,
        csv: environment,
        filter: { type: 'select', options: environments.map((value) => ({ value, label: t(`environments.${value}`) })) },
      },
    ];
  }, [t, format, branches, providers]);

  return (
    <>
      <PageHeader title={t('documents.title')} description={t('documents.description')} />
      <DataTable
        key={`${companyId ?? ''}|${search.number ?? ''}|${search.status ?? ''}`}
        caption={t('documents.title')}
        columns={columns}
        queryKey={[...documentsKey, 'list', companyId ?? null]}
        fetchPage={fetchPage}
        getRowId={(d) => d.id}
        refreshMs={INBOX_REFRESH_MS}
        searchable={false}
        initialFilters={{ ...search }}
        exportFileName={t('documents.exportFileName')}
        onRowClick={(d) => setOpen(d.id)}
      />
      <FormDialog open={open !== null} title={t('detail.title')} description={t('detail.description')} onClose={() => setOpen(null)} wide>
        {open ? <DocumentDetail id={open} /> : null}
      </FormDialog>
    </>
  );
}

function DocumentDetail({ id }: { id: string }) {
  const { t } = useTranslation('fiscal');
  const can = usePermissions();
  const found = useFiscalDocument(id);
  const resend = useResend();
  if (found.isPending) return <Spinner label={t('common:table.loading')} />;
  if (found.isError) return <ErrorState error={found.error} onRetry={() => void found.refetch()} />;
  const { document, rounds } = found.data;
  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-center gap-2">
        <span className="font-medium">
          {t(`organization:documentTypes.${document.documentType}`, { defaultValue: document.documentType })} {document.number}
        </span>
        <FiscalStatusBadge status={document.status} inContingency={document.inContingency} />
        {document.simulated ? <SimulatedMark /> : null}
      </div>
      <p className="text-sm text-muted-foreground">{t(`statusHelp.${document.status}`, { defaultValue: '' })}</p>
      {rounds.map((round) => (
        <Round key={round.id} round={round} />
      ))}
      {resend.error ? <ErrorState error={resend.error} /> : null}
      {document.canResend && can(permissions.documentResend) ? (
        <div className="flex justify-end">
          <Button
            disabled={resend.isPending}
            onClick={() => resend.mutate({ id: document.id }, { onSuccess: () => toast({ variant: 'success', title: t('detail.resent') }) })}
          >
            <RotateCw aria-hidden />
            {t('detail.resend')}
          </Button>
        </div>
      ) : null}
    </div>
  );
}

function Round({ round }: { round: FiscalRound }) {
  const { t } = useTranslation('fiscal');
  const format = useFormat();
  const title = t('detail.round', { round: round.round });
  const facts: [string, string | null | undefined][] = [
    [t('documents.provider'), round.providerName],
    [t('documents.environment'), round.environment ? t(`environments.${round.environment}`, { defaultValue: round.environment }) : null],
    [t('detail.attempts'), String(round.attempts)],
    [t('detail.settledAt'), round.settledAt ? format.dateTime(round.settledAt) : null],
    [t('detail.nextAttemptAt'), round.nextAttemptAt ? format.dateTime(round.nextAttemptAt) : null],
    [t('detail.failingSince'), round.failingSince ? format.dateTime(round.failingSince) : null],
    [t('detail.trackingId'), round.trackingId],
    [t('detail.uniqueCode'), round.uniqueCode],
  ];
  return (
    <Card className="space-y-3 p-4" aria-label={title}>
      <div className="flex flex-wrap items-center gap-2">
        <h3 className="text-sm font-semibold">{title}</h3>
        <FiscalStatusBadge status={round.status} inContingency={false} />
        {round.hasContent ? (
          <Button
            variant="outline"
            size="sm"
            className="ml-auto"
            onClick={() => void downloadFile(contentPath(round.id), t('detail.contentFileName')).catch(notifyError)}
          >
            <Download aria-hidden />
            {t('detail.download')}
          </Button>
        ) : null}
      </div>
      <FiscalReason document={round} />
      <dl className="grid gap-x-4 gap-y-1 text-sm sm:grid-cols-2">
        {facts
          .filter(([, value]) => value)
          .map(([label, value]) => (
            <div key={label}>
              <dt className="text-xs text-muted-foreground">{label}</dt>
              <dd className="break-all">{value}</dd>
            </div>
          ))}
      </dl>
    </Card>
  );
}
