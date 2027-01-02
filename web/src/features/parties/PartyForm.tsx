import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { usePartyOptions, useSaveParty, type Party, type PartyOptions } from './api';
import { orNull } from '@/shared/lib/text';
import { useActiveOrg, useOrgContext } from '@/shared/layout/org';
import { ErrorState } from '@/shared/ui/ErrorState';
import { CheckboxField, Field } from '@/shared/ui/field';
import { FormShell, TextField } from '@/shared/ui/form-dialog';
import { NativeSelect } from '@/shared/ui/input';
import { Spinner } from '@/shared/ui/misc';
import { toast } from '@/shared/ui/toast-store';

interface Props {
  existing: Party | null;
  onDone: (party: Party) => void;
  /** Para uno nuevo: lo que ya se escribió al buscarlo (su identificación o su nombre). */
  prefill?: { idNumber?: string; name?: string };
}

const kinds = ['organization', 'person'] as const;

export function PartyForm(props: Props) {
  const { t } = useTranslation('parties');
  const options = usePartyOptions();
  if (options.isPending) return <Spinner label={t('common:table.loading')} />;
  if (options.isError) return <ErrorState error={options.error} onRetry={() => void options.refetch()} />;
  return <Fields {...props} options={options.data} />;
}

function Fields({ existing, onDone, prefill, options }: Props & { options: PartyOptions }) {
  const { t } = useTranslation('parties');
  const companies = useOrgContext().data?.companies.filter((c) => c.isActive) ?? [];
  const activeCompany = useActiveOrg()?.company.id ?? '';
  const save = useSaveParty();
  const [form, setForm] = useState({
    companyId: '',
    kind: existing?.kind ?? kinds[0],
    idType: existing?.idType ?? '',
    idNumber: existing?.idNumber ?? prefill?.idNumber ?? '',
    idCheckDigit: existing?.idCheckDigit ?? '',
    firstName: existing?.firstName ?? '',
    middleName: existing?.middleName ?? '',
    lastName: existing?.lastName ?? '',
    secondLastName: existing?.secondLastName ?? '',
    legalName: existing?.legalName ?? prefill?.name ?? '',
    tradeName: existing?.tradeName ?? '',
    isActive: existing?.isActive ?? true,
  });
  const set = (change: Partial<typeof form>) => setForm({ ...form, ...change });

  const isPerson = form.kind === 'person';
  const asksCompany = existing === null && options.perCompany;
  const companyId = form.companyId || activeCompany;
  const types = withAssigned(options.idTypes, existing).filter((type) => type.kinds.includes(form.kind));
  const idType = types.find((type) => type.code === form.idType) ?? types[0];
  // Al pasar a un tipo de solo dígitos, lo ya escrito pierde lo demás (también los separadores: el servidor los quitaría).
  const digitsOnly = idType?.digitsOnly ?? false;
  const idNumber = digitsOnly ? onlyDigits(form.idNumber) : form.idNumber;
  const idCheckDigit = digitsOnly ? onlyDigits(form.idCheckDigit) : form.idCheckDigit;
  const named = isPerson ? form.firstName.trim() && form.lastName.trim() : form.legalName.trim();

  return (
    <FormShell
      error={save.error}
      disabled={save.isPending || !named || !idType || !idNumber.trim() || (asksCompany && !companyId)}
      onSubmit={() =>
        save.mutate(
          {
            id: existing?.id ?? null,
            companyId: asksCompany ? companyId : null,
            kind: form.kind,
            idType: idType?.code ?? null,
            idNumber,
            idCheckDigit: idType?.hasCheckDigit ? orNull(idCheckDigit) : null,
            firstName: isPerson ? orNull(form.firstName) : null,
            middleName: isPerson ? orNull(form.middleName) : null,
            lastName: isPerson ? orNull(form.lastName) : null,
            secondLastName: isPerson ? orNull(form.secondLastName) : null,
            legalName: isPerson ? null : orNull(form.legalName),
            tradeName: orNull(form.tradeName),
            isActive: form.isActive,
            rowVersion: existing?.rowVersion ?? null,
          },
          {
            onSuccess: (party) => {
              toast({ variant: 'success', title: t('saved', { name: party.displayName }) });
              onDone(party);
            },
          },
        )
      }
    >
      {asksCompany ? (
        <Field label={t('fields.company')} help={t('form.companyHelp')}>
          {(c) => (
            <NativeSelect {...c} required value={companyId} onChange={(e) => set({ companyId: e.target.value })}>
              {companyId ? null : <option value="">{t('choose')}</option>}
              {companies.map((company) => (
                <option key={company.id} value={company.id}>
                  {company.legalName}
                </option>
              ))}
            </NativeSelect>
          )}
        </Field>
      ) : null}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label={t('fields.kind')}>
          {(c) => (
            <NativeSelect {...c} value={form.kind} onChange={(e) => set({ kind: e.target.value })}>
              {kinds.map((kind) => (
                <option key={kind} value={kind}>
                  {t(`kinds.${kind}`)}
                </option>
              ))}
            </NativeSelect>
          )}
        </Field>
        <Field label={t('fields.idType')}>
          {(c) => (
            <NativeSelect {...c} value={idType?.code ?? ''} onChange={(e) => set({ idType: e.target.value })}>
              {types.map((type) => (
                <option key={type.code} value={type.code}>
                  {type.country ? `${type.name} (${type.country})` : type.name}
                </option>
              ))}
            </NativeSelect>
          )}
        </Field>
      </div>
      <div className="grid gap-4 sm:grid-cols-[2fr_1fr]">
        <TextField
          label={t('fields.idNumber')}
          help={idType?.help ?? (digitsOnly ? t('form.digitsOnlyHelp') : undefined)}
          required
          maxLength={60}
          inputMode={digitsOnly ? 'numeric' : undefined}
          value={idNumber}
          onChange={(value) => set({ idNumber: digitsOnly ? onlyDigits(value) : value })}
        />
        {idType?.hasCheckDigit ? (
          <TextField
            label={t('fields.checkDigit')}
            maxLength={5}
            inputMode={digitsOnly ? 'numeric' : undefined}
            value={idCheckDigit}
            onChange={(value) => set({ idCheckDigit: digitsOnly ? onlyDigits(value) : value })}
          />
        ) : null}
      </div>
      {isPerson ? (
        <div className="grid gap-4 sm:grid-cols-2">
          <TextField label={t('fields.firstName')} required maxLength={60} value={form.firstName} onChange={(firstName) => set({ firstName })} />
          <TextField label={t('fields.middleName')} maxLength={60} value={form.middleName} onChange={(middleName) => set({ middleName })} />
          <TextField label={t('fields.lastName')} required maxLength={60} value={form.lastName} onChange={(lastName) => set({ lastName })} />
          <TextField
            label={t('fields.secondLastName')}
            maxLength={60}
            value={form.secondLastName}
            onChange={(secondLastName) => set({ secondLastName })}
          />
        </div>
      ) : (
        <TextField label={t('fields.legalName')} required maxLength={200} value={form.legalName} onChange={(legalName) => set({ legalName })} />
      )}
      <TextField
        label={t('fields.tradeName')}
        help={t('form.tradeNameHelp')}
        maxLength={200}
        value={form.tradeName}
        onChange={(tradeName) => set({ tradeName })}
      />
      <CheckboxField label={t('status.active')} help={t('form.activeHelp')} checked={form.isActive} onChange={(isActive) => set({ isActive })} />
    </FormShell>
  );
}

/** El tipo que ya tiene se conserva aunque el tenant ya no trabaje en ese país: sin él, guardar lo cambiaría por otro. */
function withAssigned(types: PartyOptions['idTypes'], existing: Party | null): PartyOptions['idTypes'] {
  if (!existing || types.some((type) => type.code === existing.idType)) return types;
  const { idType: code, kind, idCheckDigit } = existing;
  return [...types, { code, name: code, country: null, kinds: [kind], hasCheckDigit: Boolean(idCheckDigit), digitsOnly: false, help: null }];
}

/** Solo los dígitos ASCII de lo escrito. */
function onlyDigits(text: string): string {
  return text.replace(/[^0-9]/g, '');
}
