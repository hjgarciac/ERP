import { useQuery } from '@tanstack/react-query';
import { Download, Plus } from 'lucide-react';
import { useCallback, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import {
  certificatePdfPath,
  certificatesKey,
  fetchCertificate,
  fetchCertificateOptions,
  fetchCertificates,
  fetchPendingCertificates,
  permissions,
  useIssueCertificate,
  useVoidCertificate,
  type Certificate,
} from './api';
import { downloadFile } from '@/features/data-transfer/api';
import { partySource } from '@/features/parties/api';
import { notifyError } from '@/shared/api/queryClient';
import { usePermissions } from '@/shared/auth/me';
import { useFormat } from '@/shared/i18n/useFormat';
import { useActiveOrg, useOrgReady } from '@/shared/layout/org';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { Button } from '@/shared/ui/button';
import { DataTable } from '@/shared/ui/data-table/DataTable';
import type { DataTableColumn, DataTableQuery } from '@/shared/ui/data-table/types';
import { ErrorState } from '@/shared/ui/ErrorState';
import { Field } from '@/shared/ui/field';
import { FormDialog, FormShell, TextField } from '@/shared/ui/form-dialog';
import { Input, NativeSelect } from '@/shared/ui/input';
import { Badge, PageHeader, Spinner } from '@/shared/ui/misc';
import { SearchSelect, type Choice } from '@/shared/ui/search-select';
import { toast } from '@/shared/ui/toast-store';

const suppliers = partySource('supplier');

interface Tax {
  code: string;
  name: string;
}

/** Comprobantes que se entregan a los proveedores por lo que la empresa les retuvo. */
export function WithholdingCertificatesPage() {
  const { t } = useTranslation('purchasing');
  usePageTitle(t('certificates.title'));
  const format = useFormat();
  const can = usePermissions();
  const org = useActiveOrg();
  const orgReady = useOrgReady();
  const branchId = org?.branch?.id;
  const companyId = org?.company.id;
  const [open, setOpen] = useState<string | null>(null);
  const [creating, setCreating] = useState(false);
  const options = useQuery({ queryKey: [...certificatesKey, 'options'], queryFn: ({ signal }) => fetchCertificateOptions(signal) });
  const taxes = useMemo<Tax[]>(() => options.data?.companies.find((c) => c.companyId === companyId)?.taxes ?? [], [options.data, companyId]);
  const fetchPage = useCallback((query: DataTableQuery, signal: AbortSignal) => fetchCertificates(branchId, query, signal), [branchId]);

  const columns = useMemo<DataTableColumn<Certificate>[]>(() => {
    const taxName = (c: Certificate) => taxes.find((x) => x.code === c.taxCode)?.name ?? c.taxCode;
    const status = (value: string) => t(`certificates.statuses.${value}`, { defaultValue: value });
    return [
      {
        id: 'number',
        header: t('certificates.number'),
        cell: (c) => (
          <button type="button" className="text-primary underline-offset-4 hover:underline" onClick={() => setOpen(c.id)}>
            {c.number ?? '—'}
          </button>
        ),
        csv: (c) => c.number ?? '',
      },
      { id: 'date', header: t('certificates.date'), cell: (c) => format.date(c.date), csv: (c) => c.date, filter: { type: 'dateRange' } },
      {
        id: 'supplier',
        header: t('certificates.supplier'),
        cell: (c) => c.supplierName ?? '—',
        csv: (c) => c.supplierName ?? '',
        filter: { type: 'choice', source: suppliers },
      },
      {
        id: 'tax',
        header: t('certificates.tax'),
        cell: taxName,
        csv: taxName,
        filter: { type: 'select', options: taxes.map((x) => ({ value: x.code, label: x.name })) },
      },
      { id: 'total', header: t('certificates.total'), align: 'end', cell: (c) => format.money(c.total, c.currency), csv: (c) => String(c.total) },
      {
        id: 'status',
        header: t('certificates.status'),
        cell: (c) => <Badge>{status(c.status)}</Badge>,
        csv: (c) => status(c.status),
        filter: { type: 'select', options: ['issued', 'voided'].map((value) => ({ value, label: status(value) })) },
      },
    ];
  }, [t, format, taxes]);

  const unused = org !== null && options.isSuccess && taxes.length === 0;
  return (
    <>
      <PageHeader
        title={t('certificates.title')}
        description={t('certificates.description')}
        actions={
          can(permissions.certificateCreate) && branchId && taxes.length > 0 ? (
            <Button onClick={() => setCreating(true)}>
              <Plus aria-hidden />
              {t('certificates.new')}
            </Button>
          ) : undefined
        }
      />
      <div className="space-y-4">
        {options.isError ? <ErrorState error={options.error} onRetry={() => void options.refetch()} /> : null}
        {unused ? <p className="text-sm text-muted-foreground">{t('certificates.notUsed')}</p> : null}
        <DataTable
          key={branchId ?? ''}
          waiting={!orgReady}
          caption={t('certificates.title')}
          columns={columns}
          queryKey={[...certificatesKey, 'list', branchId ?? null]}
          fetchPage={fetchPage}
          getRowId={(c) => c.id}
          searchable={false}
          exportFileName={t('certificates.exportFileName')}
          onRowClick={(c) => setOpen(c.id)}
        />
      </div>
      <FormDialog open={creating} title={t('certificates.new')} description={t('certificates.newDescription')} onClose={() => setCreating(false)} wide>
        {creating && branchId ? <IssueForm branchId={branchId} taxes={taxes} onDone={() => setCreating(false)} /> : null}
      </FormDialog>
      <FormDialog open={open !== null} title={t('certificates.detail')} description={t('certificates.description')} onClose={() => setOpen(null)} wide>
        {open ? <CertificateView id={open} taxes={taxes} /> : null}
      </FormDialog>
    </>
  );
}

/** Proveedor, retención y qué documentos entran; los importes los calcula la Api con lo que se retuvo en cada uno. */
function IssueForm({ branchId, taxes, onDone }: { branchId: string; taxes: readonly Tax[]; onDone: () => void }) {
  const { t } = useTranslation('purchasing');
  const format = useFormat();
  const [supplier, setSupplier] = useState<Choice | null>(null);
  const [taxCode, setTaxCode] = useState(taxes[0]?.code ?? '');
  const [excluded, setExcluded] = useState<readonly string[]>([]);
  const [notes, setNotes] = useState('');
  const issue = useIssueCertificate();
  const pending = useQuery({
    queryKey: [...certificatesKey, 'pending', branchId, supplier?.id ?? null, taxCode],
    queryFn: ({ signal }) => fetchPendingCertificates(branchId, supplier!.id, taxCode, signal),
    enabled: supplier !== null && taxCode !== '',
    staleTime: 0,
  });
  const documents = supplier ? (pending.data?.items ?? []) : [];
  // Lo normal es certificar todo lo pendiente: se desmarca lo que no va.
  const chosen = documents.filter((d) => !excluded.includes(d.documentId));

  return (
    <FormShell
      error={issue.error}
      submitLabel={t('certificates.issue')}
      disabled={issue.isPending || pending.isFetching || !supplier || chosen.length === 0}
      onSubmit={() =>
        issue.mutate(
          { branchId, supplierId: supplier!.id, taxCode, documentIds: chosen.map((d) => d.documentId), notes: notes.trim() || null },
          {
            onSuccess: ({ header }) => {
              toast({
                variant: 'success',
                title: t('certificates.issued', { number: header.number ?? '' }),
                description: format.money(header.total, header.currency),
              });
              onDone();
            },
          },
        )
      }
    >
      <div className="grid gap-4 sm:grid-cols-2">
        <SearchSelect
          label={t('certificates.supplier')}
          searchLabel={t('entry.supplierSearch')}
          emptyOption={t('certificates.chooseSupplier')}
          queryKey={suppliers.queryKey}
          fetchPage={suppliers.fetchPage}
          value={supplier}
          onChange={(value) => {
            setSupplier(value);
            setExcluded([]);
          }}
        />
        <Field label={t('certificates.tax')}>
          {(c) => (
            <NativeSelect
              {...c}
              value={taxCode}
              onChange={(e) => {
                setTaxCode(e.target.value);
                setExcluded([]);
              }}
            >
              {taxes.map((x) => (
                <option key={x.code} value={x.code}>
                  {x.name}
                </option>
              ))}
            </NativeSelect>
          )}
        </Field>
      </div>
      {supplier && pending.isPending ? <Spinner label={t('common:table.loading')} /> : null}
      {pending.isError ? <ErrorState error={pending.error} onRetry={() => void pending.refetch()} /> : null}
      {supplier && pending.isSuccess && documents.length === 0 ? <p className="text-sm text-muted-foreground">{t('certificates.none')}</p> : null}
      {documents.length > 0 ? (
        <div className="overflow-x-auto">
          <table className="w-full text-sm">
            <caption className="py-1 text-left font-medium">{t('certificates.pending')}</caption>
            <thead>
              <tr className="text-left text-muted-foreground">
                <th scope="col" className="p-2">{t('certificates.document')}</th>
                <th scope="col" className="p-2">{t('certificates.control')}</th>
                <th scope="col" className="p-2">{t('certificates.date')}</th>
                <th scope="col" className="p-2 text-right">{t('certificates.withheld')}</th>
              </tr>
            </thead>
            <tbody>
              {documents.map((d) => (
                <tr key={d.documentId} className="border-t border-border">
                  <td className="p-2">
                    <label className="flex items-center gap-2">
                      <input
                        type="checkbox"
                        checked={!excluded.includes(d.documentId)}
                        onChange={(e) =>
                          setExcluded((all) => (e.target.checked ? all.filter((id) => id !== d.documentId) : [...all, d.documentId]))
                        }
                      />
                      {`${t(`certificates.types.${d.documentType}`, { defaultValue: d.documentType })} ${d.number ?? '—'}`}
                    </label>
                  </td>
                  <td className="p-2">{d.controlNumber ?? '—'}</td>
                  <td className="p-2">{format.date(d.date)}</td>
                  <td className="p-2 text-right tabular-nums">
                    {format.money(d.taxes.find((x) => x.taxCode === taxCode)?.withheld ?? '0', d.currency)}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
          {pending.data?.nextCursor ? <p className="mt-2 text-xs text-muted-foreground">{t('certificates.more')}</p> : null}
        </div>
      ) : null}
      <Field label={t('certificates.notes')}>{(c) => <Input {...c} maxLength={1000} value={notes} onChange={(e) => setNotes(e.target.value)} />}</Field>
    </FormShell>
  );
}

function CertificateView({ id, taxes }: { id: string; taxes: readonly Tax[] }) {
  const { t } = useTranslation('purchasing');
  const format = useFormat();
  const canVoid = usePermissions()(permissions.certificateVoid);
  const [voiding, setVoiding] = useState(false);
  const found = useQuery({
    queryKey: [...certificatesKey, 'detail', id],
    queryFn: ({ signal }) => fetchCertificate(id, signal),
    // El worker genera el PDF unos segundos después de emitir.
    refetchInterval: (query) => (query.state.data && !query.state.data.header.hasPdf && query.state.dataUpdateCount < 20 ? 3000 : false),
  });
  if (found.isPending) return <Spinner label={t('common:table.loading')} />;
  if (found.isError) return <ErrorState error={found.error} onRetry={() => void found.refetch()} />;
  const { header, lines, notes, statusReason } = found.data;
  const money = (value: number | string) => format.money(value, header.currency);
  return (
    <div className="space-y-4 text-sm">
      <div className="flex flex-wrap items-center gap-2">
        <Badge>{t(`certificates.statuses.${header.status}`, { defaultValue: header.status })}</Badge>
        <p className="font-medium">{`${header.number ?? '—'} · ${format.date(header.date)} · ${header.supplierName ?? '—'}`}</p>
        {header.hasPdf ? (
          <Button
            variant="outline"
            size="sm"
            className="ml-auto"
            onClick={() => void downloadFile(certificatePdfPath(id), t('certificates.fileName')).catch(notifyError)}
          >
            <Download aria-hidden />
            {t('certificates.download')}
          </Button>
        ) : (
          <span className="ml-auto text-muted-foreground">{t('certificates.preparing')}</span>
        )}
      </div>
      <p>{taxes.find((x) => x.code === header.taxCode)?.name ?? header.taxCode}</p>
      {header.status === 'voided' && statusReason ? <p role="status">{t('certificates.voidedBecause', { reason: statusReason })}</p> : null}
      <div className="overflow-x-auto">
        <table className="w-full">
          <caption className="sr-only">{t('certificates.detail')}</caption>
          <thead>
            <tr className="text-left text-muted-foreground">
              <th scope="col" className="py-1 pr-2">{t('certificates.document')}</th>
              <th scope="col" className="py-1 pr-2">{t('certificates.control')}</th>
              <th scope="col" className="py-1 pr-2">{t('certificates.date')}</th>
              <th scope="col" className="py-1 pr-2 text-right">{t('certificates.documentTotal')}</th>
              <th scope="col" className="py-1 pr-2 text-right">{t('certificates.base')}</th>
              <th scope="col" className="py-1 pr-2 text-right">{t('certificates.rate')}</th>
              <th scope="col" className="py-1 text-right">{t('certificates.withheld')}</th>
            </tr>
          </thead>
          <tbody>
            {lines.map((l) => (
              <tr key={l.lineNumber} className="border-t border-border">
                <td className="py-1 pr-2">{`${t(`certificates.types.${l.documentType}`, { defaultValue: l.documentType })} ${l.documentNumber ?? '—'}`}</td>
                <td className="py-1 pr-2">{l.controlNumber ?? '—'}</td>
                <td className="py-1 pr-2">{format.date(l.documentDate)}</td>
                <td className="py-1 pr-2 text-right tabular-nums">{money(l.documentTotal)}</td>
                <td className="py-1 pr-2 text-right tabular-nums">{money(l.taxBase)}</td>
                <td className="py-1 pr-2 text-right tabular-nums">{`${format.number(l.rate)} %`}</td>
                <td className="py-1 text-right tabular-nums">{money(l.withheld)}</td>
              </tr>
            ))}
          </tbody>
          <tfoot>
            <tr className="border-t border-border font-medium">
              <th scope="row" colSpan={6} className="py-1 pr-2 text-left">{t('certificates.total')}</th>
              <td className="py-1 text-right tabular-nums">{money(header.total)}</td>
            </tr>
          </tfoot>
        </table>
      </div>
      {notes ? <p className="text-muted-foreground">{notes}</p> : null}
      {header.status === 'issued' && canVoid ? (
        voiding ? (
          <VoidForm certificate={header} onDone={() => setVoiding(false)} />
        ) : (
          <div className="flex justify-end">
            <Button variant="outline" onClick={() => setVoiding(true)}>
              {t('certificates.void')}
            </Button>
          </div>
        )
      ) : null}
    </div>
  );
}

function VoidForm({ certificate, onDone }: { certificate: Certificate; onDone: () => void }) {
  const { t } = useTranslation('purchasing');
  const annul = useVoidCertificate();
  const [reason, setReason] = useState('');
  return (
    <FormShell
      error={annul.error}
      submitLabel={t('certificates.confirmVoid')}
      disabled={annul.isPending || !reason.trim()}
      onSubmit={() =>
        annul.mutate(
          { id: certificate.id, reason: reason.trim(), rowVersion: certificate.rowVersion },
          {
            onSuccess: () => {
              toast({ variant: 'success', title: t('certificates.voided') });
              onDone();
            },
          },
        )
      }
    >
      <p>{t('certificates.voidHelp')}</p>
      <TextField label={t('certificates.reason')} required maxLength={500} value={reason} onChange={setReason} />
    </FormShell>
  );
}
