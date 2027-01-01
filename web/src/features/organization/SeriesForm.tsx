import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useOrganizationOptions, useSaveSeries, type NumberingSeries } from './api';
import { FormShell, TextField } from '@/shared/ui/form-dialog';
import { BranchSelect } from './StructureForms';
import { useOrgContext } from '@/shared/layout/org';
import { ErrorState } from '@/shared/ui/ErrorState';
import { CheckboxField, Field } from '@/shared/ui/field';
import { NativeSelect } from '@/shared/ui/input';
import { Spinner } from '@/shared/ui/misc';
import { toast } from '@/shared/ui/toast-store';

/** Quince cifras como máximo: siguen siendo exactas como número. */
const digits = (value: string, maximum = 15) => value.replace(/\D/g, '').slice(0, maximum);
const toNumber = (value: string) => (value === '' ? null : Number(value));
const todayIn = (timeZone: string) => new Intl.DateTimeFormat('sv-SE', { timeZone }).format(new Date());

/** Una serie que ya numeró solo cambia hasta cuándo sirve, sus avisos y su estado. */
export function SeriesForm({ existing, branchId, onDone }: { existing: NumberingSeries | null; branchId: string; onDone: () => void }) {
  const { t } = useTranslation('organization');
  const branches = useOrgContext().data?.branches ?? [];
  const options = useOrganizationOptions();
  const save = useSaveSeries();
  const [form, setForm] = useState({
    branchId: existing?.branchId ?? branchId,
    documentType: existing?.documentType ?? '',
    code: existing?.code ?? '',
    prefix: existing?.prefix ?? '',
    rangeFrom: String(existing?.rangeFrom ?? '1'),
    rangeTo: String(existing?.rangeTo ?? ''),
    nextNumber: String(existing?.nextNumber ?? ''),
    validFrom: existing?.validFrom ?? '',
    validTo: existing?.validTo ?? '',
    isFiscal: existing?.isFiscal ?? false,
    alertPercent: existing ? String(existing.alertPercent ?? '') : '90',
    alertDays: existing ? String(existing.alertDays ?? '') : '30',
    isActive: existing?.isActive ?? true,
    numberPeriod: existing?.numberPeriod ?? '',
    numberDigits: String(existing?.numberDigits ?? ''),
  });
  const set = (change: Partial<typeof form>) => setForm({ ...form, ...change });
  const locked = existing?.inUse ?? false;
  // Empieza hoy, con la fecha de la sucursal que se elija.
  const branch = branches.find((b) => b.id === form.branchId);
  const validFrom = form.validFrom || (branch ? todayIn(branch.timeZone) : '');

  if (options.isPending) return <Spinner label={t('common:table.loading')} />;
  if (options.isError) return <ErrorState error={options.error} onRetry={() => void options.refetch()} />;
  const types = [...new Set([...options.data.documentTypes, ...(existing ? [existing.documentType] : [])])];
  if (types.length === 0) return <p className="text-sm">{t('numbering.noDocumentTypes')}</p>;

  return (
    <FormShell
      error={save.error}
      disabled={save.isPending || !form.branchId || !form.documentType || !form.code.trim() || !form.rangeFrom || !validFrom}
      onSubmit={() =>
        save.mutate(
          {
            id: existing?.id ?? null,
            branchId: form.branchId,
            documentType: form.documentType,
            code: form.code.trim(),
            prefix: form.prefix.trim(),
            rangeFrom: toNumber(form.rangeFrom),
            rangeTo: toNumber(form.rangeTo),
            // Si ya numeró, el siguiente lo lleva el servidor: aquí podría estar atrasado.
            nextNumber: locked ? null : toNumber(form.nextNumber),
            validFrom,
            validTo: form.validTo || null,
            isFiscal: form.isFiscal,
            alertPercent: toNumber(form.alertPercent),
            alertDays: toNumber(form.alertDays),
            isActive: form.isActive,
            version: existing?.version ?? null,
            numberPeriod: form.numberPeriod || null,
            numberDigits: toNumber(form.numberDigits),
          },
          {
            onSuccess: () => {
              toast({ variant: 'success', title: t('saved', { name: form.code.trim().toUpperCase() }) });
              onDone();
            },
          },
        )
      }
    >
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label={t('warehouses.branch')}>
          {(c) => <BranchSelect {...c} disabled={existing !== null} all={t('choose')} value={form.branchId} onChange={(value) => set({ branchId: value })} />}
        </Field>
        <Field label={t('numbering.documentType')}>
          {(c) => (
            <NativeSelect {...c} required disabled={locked} value={form.documentType} onChange={(e) => set({ documentType: e.target.value })}>
              <option value="">{t('choose')}</option>
              {types.map((code) => (
                <option key={code} value={code}>
                  {t(`documentTypes.${code}`, { defaultValue: code })}
                </option>
              ))}
            </NativeSelect>
          )}
        </Field>
        <TextField
          label={t('code')}
          help={t('numbering.codeHelp')}
          required
          disabled={locked}
          maxLength={20}
          value={form.code}
          onChange={(code) => set({ code })}
        />
        <TextField label={t('numbering.prefix')} disabled={locked} maxLength={20} value={form.prefix} onChange={(prefix) => set({ prefix })} />
      </div>
      <div className="grid gap-4 sm:grid-cols-3">
        <TextField
          label={t('numbering.from')}
          required
          disabled={locked}
          inputMode="numeric"
          value={form.rangeFrom}
          onChange={(value) => set({ rangeFrom: digits(value) })}
        />
        <TextField
          label={t('numbering.to')}
          help={t('numbering.toHelp')}
          inputMode="numeric"
          value={form.rangeTo}
          onChange={(value) => set({ rangeTo: digits(value) })}
        />
        <TextField
          label={t('numbering.next')}
          help={t('numbering.nextHelp')}
          disabled={locked}
          inputMode="numeric"
          value={form.nextNumber}
          onChange={(value) => set({ nextNumber: digits(value) })}
        />
      </div>
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label={t('numbering.numberPeriod')} help={t('numbering.numberPeriodHelp')}>
          {(c) => (
            <NativeSelect {...c} disabled={locked} value={form.numberPeriod} onChange={(e) => set({ numberPeriod: e.target.value })}>
              <option value="">{t('numbering.numberPeriods.none')}</option>
              {['year', 'year_month'].map((period) => (
                <option key={period} value={period}>
                  {t(`numbering.numberPeriods.${period}`)}
                </option>
              ))}
            </NativeSelect>
          )}
        </Field>
        <TextField
          label={t('numbering.numberDigits')}
          help={t('numbering.numberDigitsHelp')}
          disabled={locked}
          inputMode="numeric"
          value={form.numberDigits}
          onChange={(value) => set({ numberDigits: digits(value, 2) })}
        />
      </div>
      <div className="grid gap-4 sm:grid-cols-2">
        <TextField label={t('numbering.validFrom')} required disabled={locked} type="date" value={validFrom} onChange={(value) => set({ validFrom: value })} />
        <TextField label={t('numbering.validTo')} help={t('numbering.validToHelp')} type="date" value={form.validTo} onChange={(validTo) => set({ validTo })} />
        <TextField
          label={t('numbering.alertPercent')}
          help={t('numbering.alertHelp')}
          inputMode="numeric"
          value={form.alertPercent}
          onChange={(value) => set({ alertPercent: digits(value, 3) })}
        />
        <TextField
          label={t('numbering.alertDays')}
          help={t('numbering.alertHelp')}
          inputMode="numeric"
          value={form.alertDays}
          onChange={(value) => set({ alertDays: digits(value, 3) })}
        />
      </div>
      <CheckboxField
        label={t('numbering.fiscal')}
        help={t('numbering.fiscalHelp')}
        disabled={locked}
        checked={form.isFiscal}
        onChange={(isFiscal) => set({ isFiscal })}
      />
      <CheckboxField label={t('active')} help={t('numbering.activeHelp')} checked={form.isActive} onChange={(isActive) => set({ isActive })} />
    </FormShell>
  );
}
