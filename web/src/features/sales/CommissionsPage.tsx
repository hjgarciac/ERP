import { Ban, CalendarClock, Plus } from 'lucide-react';
import { useCallback, useId, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import {
  commissionRatesKey,
  fetchCommissionRates,
  permissions,
  useEndCommissionRate,
  useRegisterCommissionRate,
  useVoidCommissionRate,
  type CommissionRate,
} from './api';
import { partySource, permissions as partiesPermissions } from '@/features/parties/api';
import { usePermissions } from '@/shared/auth/me';
import { todayIn } from '@/shared/i18n/today';
import { useFormat } from '@/shared/i18n/useFormat';
import { useActiveOrg, useOrgReady } from '@/shared/layout/org';
import { cn } from '@/shared/lib/cn';
import { orNull } from '@/shared/lib/text';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { validityOn } from '@/shared/lib/validity';
import { Button } from '@/shared/ui/button';
import { ConfirmDialog } from '@/shared/ui/confirm-dialog';
import { ChoiceFilter } from '@/shared/ui/data-table/ChoiceFilter';
import { DataTable } from '@/shared/ui/data-table/DataTable';
import type { DataTableColumn, DataTableQuery } from '@/shared/ui/data-table/types';
import { CheckboxField, Field } from '@/shared/ui/field';
import { FormDialog, FormShell, TextField } from '@/shared/ui/form-dialog';
import { NativeSelect } from '@/shared/ui/input';
import { Badge, PageHeader } from '@/shared/ui/misc';
import { SearchSelect, type Choice } from '@/shared/ui/search-select';
import { toast } from '@/shared/ui/toast-store';

const salespeople = partySource('salesperson');

/** Porcentajes de comisión de la empresa activa: el general y los propios de cada vendedor (ADR-0037). */
export function CommissionsPage() {
  const { t } = useTranslation('sales');
  usePageTitle(t('commissions.title'));
  const org = useActiveOrg();
  const orgReady = useOrgReady();
  return (
    <>
      <PageHeader title={t('commissions.title')} description={t('commissions.description')} />
      {orgReady && !org ? (
        <p className="text-sm text-muted-foreground">{t('commissions.noCompany')}</p>
      ) : (
        // Otra empresa tiene otros porcentajes: se empieza de nuevo, sin formularios a medias de la anterior.
        <RateTable key={org?.company.id} companyId={org?.company.id} timeZone={org?.branch?.timeZone} />
      )}
    </>
  );
}

function RateTable({ companyId, timeZone }: { companyId: string | undefined; timeZone: string | undefined }) {
  const { t } = useTranslation('sales');
  const id = useId();
  const format = useFormat();
  const can = usePermissions();
  const canManage = can(permissions.commissionManage);
  const canChooseParty = can(partiesPermissions.read);
  const voidRate = useVoidCommissionRate(companyId ?? '');
  const [salespersonId, setSalespersonId] = useState('');
  const [history, setHistory] = useState(false);
  const [registering, setRegistering] = useState(false);
  const [ending, setEnding] = useState<CommissionRate | null>(null);
  const [voiding, setVoiding] = useState<CommissionRate | null>(null);
  const today = todayIn(timeZone ?? format.timeZone);

  const filter = useMemo(
    () => ({ ...(salespersonId ? { salespersonId } : {}), ...(history ? {} : { endsFrom: today }) }),
    [salespersonId, history, today],
  );
  const fetchPage = useCallback(
    (query: DataTableQuery, signal: AbortSignal) => fetchCommissionRates(companyId!, filter, query, signal),
    [companyId, filter],
  );
  const nameOf = useCallback(
    (rate: CommissionRate) => (rate.salespersonId ? (rate.salespersonName ?? t('commissions.unknown')) : t('commissions.general')),
    [t],
  );

  const columns = useMemo<DataTableColumn<CommissionRate>[]>(() => {
    const range = (rate: CommissionRate) =>
      rate.validTo
        ? t('commissions.range', { from: format.date(rate.validFrom), to: format.date(rate.validTo) })
        : t('commissions.openRange', { from: format.date(rate.validFrom) });
    const situation = (rate: CommissionRate) => t(`commissions.validity.${validityOn(rate, today)}`);
    return [
      {
        id: 'appliesTo',
        header: t('commissions.appliesTo'),
        cell: (rate) => <span className={cn('font-medium', !rate.salespersonId && 'text-primary')}>{nameOf(rate)}</span>,
        csv: nameOf,
      },
      {
        id: 'percent',
        header: t('commissions.percent'),
        align: 'end',
        cell: (rate) => (
          <span className={cn('whitespace-nowrap', rate.isVoided && 'text-muted-foreground line-through')}>{`${format.quantity(rate.percent)} %`}</span>
        ),
        csv: (rate) => ({ decimal: String(rate.percent) }),
      },
      {
        id: 'validity',
        header: t('commissions.validityTitle'),
        cell: (rate) => (
          <>
            <Badge className={validityOn(rate, today) === 'current' ? 'border-primary text-primary' : undefined}>{situation(rate)}</Badge>{' '}
            <span className="text-muted-foreground">{range(rate)}</span>
          </>
        ),
        csv: (rate) => `${situation(rate)}: ${range(rate)}`,
      },
      ...(canManage
        ? [
            {
              id: 'actions',
              header: t('list.actions'),
              align: 'end' as const,
              cell: (rate: CommissionRate) =>
                rate.isVoided ? null : (
                  <div className="flex justify-end gap-1">
                    <Button
                      variant="ghost"
                      size="icon"
                      aria-label={t('commissions.changeEndNamed', { name: nameOf(rate), from: format.date(rate.validFrom) })}
                      onClick={() => setEnding(rate)}
                    >
                      <CalendarClock aria-hidden />
                    </Button>
                    <Button
                      variant="ghost"
                      size="icon"
                      aria-label={t('commissions.voidNamed', { name: nameOf(rate), from: format.date(rate.validFrom) })}
                      onClick={() => setVoiding(rate)}
                    >
                      <Ban aria-hidden />
                    </Button>
                  </div>
                ),
            },
          ]
        : []),
    ];
  }, [t, format, today, canManage, nameOf]);

  return (
    <>
      <div className="mb-4 flex flex-wrap items-end justify-between gap-4">
        <div className="flex flex-wrap items-end gap-4">
          {canChooseParty ? (
            <ChoiceFilter id={`${id}-s`} label={t('commissions.salesperson')} source={salespeople} value={salespersonId} onChange={setSalespersonId} />
          ) : null}
          <CheckboxField label={t('commissions.history')} help={t('commissions.historyHelp')} checked={history} onChange={setHistory} />
        </div>
        {canManage ? (
          <Button disabled={!companyId} onClick={() => setRegistering(true)}>
            <Plus aria-hidden />
            {t('commissions.register')}
          </Button>
        ) : null}
      </div>
      <DataTable
        // Otro filtro empieza por su primera página: el cursor anterior no le sirve.
        key={JSON.stringify(filter)}
        caption={t('commissions.title')}
        waiting={!companyId}
        columns={columns}
        queryKey={[...commissionRatesKey, companyId ?? null, filter]}
        fetchPage={fetchPage}
        getRowId={(rate) => rate.id}
        searchable={false}
        exportFileName={t('commissions.exportFileName')}
      />
      <FormDialog
        open={registering}
        title={t('commissions.register')}
        description={t('commissions.registerDescription')}
        onClose={() => setRegistering(false)}
      >
        <RateForm companyId={companyId ?? ''} today={today} canChooseSalesperson={canChooseParty} onDone={() => setRegistering(false)} />
      </FormDialog>
      <FormDialog
        open={ending !== null}
        title={t('commissions.endTitle', { name: ending ? nameOf(ending) : '' })}
        description={t('commissions.endDescription')}
        onClose={() => setEnding(null)}
      >
        {ending ? <EndRateForm companyId={companyId ?? ''} rate={ending} onDone={() => setEnding(null)} /> : null}
      </FormDialog>
      <ConfirmDialog
        open={voiding !== null}
        onOpenChange={() => setVoiding(null)}
        title={t('commissions.voidTitle', { name: voiding ? nameOf(voiding) : '' })}
        description={t('commissions.voidDescription')}
        confirmLabel={t('commissions.void')}
        destructive
        onConfirm={() => {
          if (voiding) voidRate.mutate({ id: voiding.id }, { onSuccess: () => toast({ variant: 'success', title: t('commissions.voided') }) });
        }}
      />
    </>
  );
}

function RateForm({
  companyId,
  today,
  canChooseSalesperson,
  onDone,
}: {
  companyId: string;
  today: string;
  canChooseSalesperson: boolean;
  onDone: () => void;
}) {
  const { t } = useTranslation('sales');
  const register = useRegisterCommissionRate(companyId);
  const [own, setOwn] = useState(false);
  const [salesperson, setSalesperson] = useState<Choice | null>(null);
  const [form, setForm] = useState({ percent: '', validFrom: today, validTo: '' });
  const set = (change: Partial<typeof form>) => setForm({ ...form, ...change });
  return (
    <FormShell
      error={register.error}
      disabled={register.isPending || (own && !salesperson) || !form.percent || !form.validFrom}
      onSubmit={() =>
        register.mutate(
          { salespersonId: own ? (salesperson?.id ?? null) : null, percent: form.percent, validFrom: form.validFrom, validTo: orNull(form.validTo) },
          {
            onSuccess: () => {
              toast({ variant: 'success', title: t('commissions.registered') });
              onDone();
            },
          },
        )
      }
    >
      <Field label={t('commissions.appliesTo')} help={t(canChooseSalesperson ? 'commissions.appliesToHelp' : 'commissions.noPartyAccess')}>
        {(c) => (
          <NativeSelect {...c} value={own ? 'own' : 'general'} onChange={(e) => setOwn(e.target.value === 'own')}>
            <option value="general">{t('commissions.general')}</option>
            {canChooseSalesperson ? <option value="own">{t('commissions.own')}</option> : null}
          </NativeSelect>
        )}
      </Field>
      {own ? (
        <SearchSelect
          label={t('commissions.salesperson')}
          searchLabel={t('commissions.searchSalesperson')}
          emptyOption={t('commissions.choose')}
          queryKey={salespeople.queryKey}
          fetchPage={salespeople.fetchPage}
          value={salesperson}
          onChange={setSalesperson}
        />
      ) : null}
      <TextField
        label={t('commissions.percent')}
        help={t('commissions.percentHelp')}
        type="number"
        min={0}
        step="any"
        required
        value={form.percent}
        onChange={(percent) => set({ percent })}
      />
      <div className="grid gap-4 sm:grid-cols-2">
        <TextField
          label={t('commissions.validFrom')}
          help={t('commissions.validFromHelp')}
          type="date"
          required
          value={form.validFrom}
          onChange={(validFrom) => set({ validFrom })}
        />
        <TextField label={t('commissions.validTo')} help={t('commissions.validToHelp')} type="date" value={form.validTo} onChange={(validTo) => set({ validTo })} />
      </div>
    </FormShell>
  );
}

function EndRateForm({ companyId, rate, onDone }: { companyId: string; rate: CommissionRate; onDone: () => void }) {
  const { t } = useTranslation('sales');
  const end = useEndCommissionRate(companyId);
  const [validTo, setValidTo] = useState(rate.validTo ?? '');
  return (
    <FormShell
      error={end.error}
      disabled={end.isPending}
      onSubmit={() =>
        end.mutate(
          { id: rate.id, validTo: orNull(validTo), rowVersion: rate.rowVersion },
          {
            onSuccess: () => {
              toast({ variant: 'success', title: t('commissions.ended') });
              onDone();
            },
          },
        )
      }
    >
      <TextField label={t('commissions.validTo')} help={t('commissions.validToHelp')} type="date" value={validTo} onChange={setValidTo} />
    </FormShell>
  );
}
