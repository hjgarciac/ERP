import { useQuery } from '@tanstack/react-query';
import { Plus } from 'lucide-react';
import { useCallback, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { isPositive, sumDecimals, toDecimal } from './amounts';
import {
  fetchPartyItems,
  fetchWithholding,
  fetchWithholdingOptions,
  fetchWithholdings,
  itemsKey,
  partyChoices,
  permissions,
  useRegisterWithholding,
  useVoidWithholding,
  withholdingsKey,
  type OpenItem,
  type Withholding,
} from './api';
import { usePermissions } from '@/shared/auth/me';
import { todayIn } from '@/shared/i18n/today';
import { useFormat } from '@/shared/i18n/useFormat';
import { useActiveOrg, useOrgReady, type OrgBranch, type OrgCompany } from '@/shared/layout/org';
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

interface Tax {
  code: string;
  name: string;
}

/** Comprobantes que entregan los clientes: lo que retuvieron abona sus facturas. */
export function WithholdingsPage() {
  const { t } = useTranslation('receivables');
  usePageTitle(t('withholdings.title'));
  const format = useFormat();
  const can = usePermissions();
  const org = useActiveOrg();
  const orgReady = useOrgReady();
  const branchId = org?.branch?.id;
  const companyId = org?.company.id;
  const [open, setOpen] = useState<string | null>(null);
  const [creating, setCreating] = useState(false);
  const options = useQuery({ queryKey: [...withholdingsKey, 'options'], queryFn: ({ signal }) => fetchWithholdingOptions(signal) });
  const taxes = useMemo<Tax[]>(() => options.data?.companies.find((c) => c.companyId === companyId)?.taxes ?? [], [options.data, companyId]);
  const fetchPage = useCallback((query: DataTableQuery, signal: AbortSignal) => fetchWithholdings(branchId, query, signal), [branchId]);

  const columns = useMemo<DataTableColumn<Withholding>[]>(() => {
    const taxName = (w: Withholding) => taxes.find((x) => x.code === w.taxCode)?.name ?? w.taxCode;
    const status = (value: string) => t(`withholdings.statuses.${value}`, { defaultValue: value });
    return [
      {
        id: 'number',
        header: t('withholdings.number'),
        cell: (w) => (
          <button type="button" className="text-primary underline-offset-4 hover:underline" onClick={() => setOpen(w.id)}>
            {w.number}
          </button>
        ),
        csv: (w) => w.number,
      },
      { id: 'date', header: t('withholdings.postingDate'), cell: (w) => format.date(w.postingDate), csv: (w) => w.postingDate, filter: { type: 'dateRange' } },
      { id: 'certificateDate', header: t('withholdings.certificateDate'), cell: (w) => format.date(w.certificateDate), csv: (w) => w.certificateDate },
      {
        id: 'party',
        header: t('receivable.party'),
        cell: (w) => w.partyName ?? '—',
        csv: (w) => w.partyName ?? '',
        filter: { type: 'choice', source: partyChoices.receivable },
      },
      {
        id: 'tax',
        header: t('withholdings.tax'),
        cell: taxName,
        csv: taxName,
        filter: { type: 'select', options: taxes.map((x) => ({ value: x.code, label: x.name })) },
      },
      { id: 'amount', header: t('withholdings.amount'), align: 'end', cell: (w) => format.money(w.amount, w.currency), csv: (w) => String(w.amount) },
      {
        id: 'status',
        header: t('withholdings.status'),
        cell: (w) => <Badge>{status(w.status)}</Badge>,
        csv: (w) => status(w.status),
        filter: { type: 'select', options: ['registered', 'voided'].map((value) => ({ value, label: status(value) })) },
      },
    ];
  }, [t, format, taxes]);

  const unused = org !== null && options.isSuccess && taxes.length === 0;
  return (
    <>
      <PageHeader
        title={t('withholdings.title')}
        description={t('withholdings.description')}
        actions={
          can(permissions.withholdingCreate) && branchId && taxes.length > 0 ? (
            <Button onClick={() => setCreating(true)}>
              <Plus aria-hidden />
              {t('withholdings.new')}
            </Button>
          ) : undefined
        }
      />
      <div className="space-y-4">
        {options.isError ? <ErrorState error={options.error} onRetry={() => void options.refetch()} /> : null}
        {unused ? <p className="text-sm text-muted-foreground">{t('withholdings.notUsed')}</p> : null}
        <DataTable
          key={branchId ?? ''}
          waiting={!orgReady}
          caption={t('withholdings.title')}
          columns={columns}
          queryKey={[...withholdingsKey, 'list', branchId ?? null]}
          fetchPage={fetchPage}
          getRowId={(w) => w.id}
          searchable={false}
          exportFileName={t('withholdings.exportFileName')}
          onRowClick={(w) => setOpen(w.id)}
        />
      </div>
      <FormDialog open={creating} title={t('withholdings.new')} description={t('withholdings.newDescription')} onClose={() => setCreating(false)} wide>
        {creating && org?.branch ? <RegisterForm company={org.company} branch={org.branch} taxes={taxes} onDone={() => setCreating(false)} /> : null}
      </FormDialog>
      <FormDialog open={open !== null} title={t('withholdings.detail')} description={t('withholdings.description')} onClose={() => setOpen(null)} wide>
        {open ? <WithholdingView id={open} taxes={taxes} /> : null}
      </FormDialog>
    </>
  );
}

/** Lo que dice el comprobante de cada factura, como se escribió. Vacío = la factura no está en él. */
interface Entry {
  taxBase: string;
  amount: string;
}
const blank: Entry = { taxBase: '', amount: '' };

function RegisterForm({ company, branch, taxes, onDone }: { company: OrgCompany; branch: OrgBranch; taxes: readonly Tax[]; onDone: () => void }) {
  const { t } = useTranslation('receivables');
  const format = useFormat();
  const canRead = usePermissions()(permissions.receivableRead);
  const today = todayIn(branch.timeZone);
  const [party, setParty] = useState<Choice | null>(null);
  const [form, setForm] = useState({ taxCode: taxes[0]?.code ?? '', number: '', certificateDate: today, notes: '' });
  const [entries, setEntries] = useState<Record<string, Entry>>({});
  const set = (change: Partial<typeof form>) => setForm({ ...form, ...change });
  const register = useRegisterWithholding();
  const open = useQuery({
    queryKey: [...itemsKey('receivable'), 'party', company.id, party?.id ?? null],
    queryFn: ({ signal }) => fetchPartyItems('receivable', company.id, party!.id, signal),
    enabled: party !== null && canRead,
    staleTime: 0,
  });
  const charges = party ? (open.data?.items.filter((i) => i.nature === 'charge' && i.branchId === branch.id) ?? []) : [];
  const entryOf = (item: OpenItem) => entries[item.id] ?? blank;
  const written = charges.filter((i) => entryOf(i).taxBase.trim() !== '' || entryOf(i).amount.trim() !== '');
  const exceedsBase = ({ taxBase, amount }: Entry) => isPositive(taxBase) && isPositive(amount) && Number(toDecimal(amount)) > Number(toDecimal(taxBase));
  // La partida puede llevarse en otra moneda: entonces lo compara la Api.
  const exceedsBalance = (item: OpenItem) =>
    item.currency === company.baseCurrency && isPositive(entryOf(item).amount) && Number(toDecimal(entryOf(item).amount)) > Number(item.balance);
  const valid = written.every((i) => isPositive(entryOf(i).taxBase) && isPositive(entryOf(i).amount) && !exceedsBase(entryOf(i)) && !exceedsBalance(i));
  const total = sumDecimals(written.filter((i) => isPositive(entryOf(i).amount)).map((i) => toDecimal(entryOf(i).amount)));

  return (
    <FormShell
      error={register.error}
      submitLabel={t('withholdings.submit')}
      disabled={register.isPending || !party || !form.taxCode || !form.number.trim() || !form.certificateDate || written.length === 0 || !valid}
      onSubmit={() =>
        register.mutate(
          {
            branchId: branch.id,
            partyId: party!.id,
            taxCode: form.taxCode,
            number: form.number.trim(),
            certificateDate: form.certificateDate,
            lines: written.map((i) => ({ itemId: i.id, taxBase: toDecimal(entryOf(i).taxBase), amount: toDecimal(entryOf(i).amount) })),
            notes: form.notes.trim() || null,
          },
          {
            onSuccess: ({ header }) => {
              toast({
                variant: 'success',
                title: t('withholdings.registered', { number: header.number }),
                description: format.money(header.amount, header.currency),
              });
              onDone();
            },
          },
        )
      }
    >
      <SearchSelect
        label={t('receivable.party')}
        searchLabel={t('receivable.partySearch')}
        emptyOption={t('receivable.noParty')}
        queryKey={partyChoices.receivable.queryKey}
        fetchPage={partyChoices.receivable.fetchPage}
        value={party}
        onChange={(value) => {
          setParty(value);
          setEntries({});
        }}
      />
      <div className="grid gap-4 sm:grid-cols-3">
        <Field label={t('withholdings.tax')}>
          {(c) => (
            <NativeSelect {...c} value={form.taxCode} onChange={(e) => set({ taxCode: e.target.value })}>
              {taxes.map((x) => (
                <option key={x.code} value={x.code}>
                  {x.name}
                </option>
              ))}
            </NativeSelect>
          )}
        </Field>
        <TextField label={t('withholdings.number')} required maxLength={30} value={form.number} onChange={(number) => set({ number })} />
        <TextField
          label={t('withholdings.certificateDate')}
          required
          type="date"
          value={form.certificateDate}
          onChange={(certificateDate) => set({ certificateDate })}
        />
      </div>
      {party && !canRead ? <p className="text-sm text-muted-foreground">{t('withholdings.cannotRead')}</p> : null}
      {party && open.isLoading ? <Spinner label={t('common:table.loading')} /> : null}
      {open.isError ? <ErrorState error={open.error} onRetry={() => void open.refetch()} /> : null}
      {party && open.isSuccess && charges.length === 0 ? <p className="text-sm text-muted-foreground">{t('withholdings.none')}</p> : null}
      {charges.length > 0 ? (
        <div className="overflow-x-auto">
          <table className="w-full text-sm">
            <caption className="py-1 text-left font-medium">{t('withholdings.invoices')}</caption>
            <thead>
              <tr className="text-left text-muted-foreground">
                <th scope="col" className="p-2">{t('withholdings.invoice')}</th>
                <th scope="col" className="p-2 text-right">{t('withholdings.balance')}</th>
                <th scope="col" className="p-2">{`${t('withholdings.base')} (${company.baseCurrency})`}</th>
                <th scope="col" className="p-2">{`${t('withholdings.withheld')} (${company.baseCurrency})`}</th>
              </tr>
            </thead>
            <tbody>
              {charges.map((item) => {
                const entry = entryOf(item);
                const number = item.number ?? '—';
                const problem = exceedsBalance(item) ? t('withholdings.exceeds') : exceedsBase(entry) ? t('withholdings.exceedsBase') : null;
                const change = (patch: Partial<Entry>) => setEntries((all) => ({ ...all, [item.id]: { ...entry, ...patch } }));
                return (
                  <tr key={item.id} className="border-t border-border">
                    <td className="p-2">{`${number} · ${format.date(item.documentDate)}`}</td>
                    <td className="p-2 text-right tabular-nums">{format.money(item.balance, item.currency)}</td>
                    <td className="p-2">
                      <Input
                        aria-label={t('withholdings.baseOf', { number })}
                        inputMode="decimal"
                        autoComplete="off"
                        className="w-36"
                        value={entry.taxBase}
                        onChange={(e) => change({ taxBase: e.target.value })}
                      />
                    </td>
                    <td className="p-2">
                      <Input
                        aria-label={t('withholdings.withheldOf', { number })}
                        inputMode="decimal"
                        autoComplete="off"
                        className="w-36"
                        aria-invalid={problem ? true : undefined}
                        value={entry.amount}
                        onChange={(e) => change({ amount: e.target.value })}
                      />
                      {problem ? <p className="mt-1 text-xs text-destructive">{problem}</p> : null}
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
      ) : null}
      {written.length > 0 ? (
        <p className="text-right text-sm font-medium" aria-live="polite">{`${t('withholdings.total')}: ${format.money(total, company.baseCurrency)}`}</p>
      ) : null}
      <TextField label={t('withholdings.notes')} maxLength={1000} value={form.notes} onChange={(notes) => set({ notes })} />
    </FormShell>
  );
}

function WithholdingView({ id, taxes }: { id: string; taxes: readonly Tax[] }) {
  const { t } = useTranslation('receivables');
  const format = useFormat();
  const canVoid = usePermissions()(permissions.withholdingVoid);
  const [voiding, setVoiding] = useState(false);
  const found = useQuery({ queryKey: [...withholdingsKey, 'detail', id], queryFn: ({ signal }) => fetchWithholding(id, signal) });
  if (found.isPending) return <Spinner label={t('common:table.loading')} />;
  if (found.isError) return <ErrorState error={found.error} onRetry={() => void found.refetch()} />;
  const { header, lines, notes, voidReason } = found.data;
  const money = (value: number | string) => format.money(value, header.currency);
  return (
    <div className="space-y-4 text-sm">
      <p className="font-medium">
        <Badge>{t(`withholdings.statuses.${header.status}`, { defaultValue: header.status })}</Badge>{' '}
        {`${header.number} · ${format.date(header.certificateDate)} · ${header.partyName ?? '—'}`}
      </p>
      <p>{taxes.find((x) => x.code === header.taxCode)?.name ?? header.taxCode}</p>
      {header.status === 'voided' && voidReason ? <p role="status">{t('withholdings.voidedBecause', { reason: voidReason })}</p> : null}
      <div className="overflow-x-auto">
        <table className="w-full">
          <caption className="sr-only">{t('withholdings.detail')}</caption>
          <thead>
            <tr className="text-left text-muted-foreground">
              <th scope="col" className="py-1 pr-2">{t('withholdings.document')}</th>
              <th scope="col" className="py-1 pr-2 text-right">{t('withholdings.base')}</th>
              <th scope="col" className="py-1 text-right">{t('withholdings.withheld')}</th>
            </tr>
          </thead>
          <tbody>
            {lines.map((l) => (
              <tr key={l.lineNumber} className="border-t border-border">
                <td className="py-1 pr-2">
                  {`${t(`sources.${l.documentType}`, { defaultValue: l.documentType })} ${l.documentNumber ?? '—'} · ${format.date(l.documentDate)}`}
                </td>
                <td className="py-1 pr-2 text-right tabular-nums">{money(l.taxBase)}</td>
                <td className="py-1 text-right tabular-nums">{money(l.amount)}</td>
              </tr>
            ))}
          </tbody>
          <tfoot>
            <tr className="border-t border-border font-medium">
              <th scope="row" colSpan={2} className="py-1 pr-2 text-left">{t('withholdings.total')}</th>
              <td className="py-1 text-right tabular-nums">{money(header.amount)}</td>
            </tr>
          </tfoot>
        </table>
      </div>
      {notes ? <p className="text-muted-foreground">{notes}</p> : null}
      {header.status === 'registered' && canVoid ? (
        voiding ? (
          <VoidForm id={id} onDone={() => setVoiding(false)} />
        ) : (
          <div className="flex justify-end">
            <Button variant="outline" onClick={() => setVoiding(true)}>
              {t('withholdings.void')}
            </Button>
          </div>
        )
      ) : null}
    </div>
  );
}

function VoidForm({ id, onDone }: { id: string; onDone: () => void }) {
  const { t } = useTranslation('receivables');
  const annul = useVoidWithholding();
  const [reason, setReason] = useState('');
  return (
    <FormShell
      error={annul.error}
      submitLabel={t('withholdings.confirmVoid')}
      disabled={annul.isPending || !reason.trim()}
      onSubmit={() =>
        annul.mutate(
          { id, reason: reason.trim() },
          {
            onSuccess: () => {
              toast({ variant: 'success', title: t('withholdings.voided') });
              onDone();
            },
          },
        )
      }
    >
      <p>{t('withholdings.voidHelp')}</p>
      <TextField label={t('withholdings.reason')} required maxLength={500} value={reason} onChange={setReason} />
    </FormShell>
  );
}
