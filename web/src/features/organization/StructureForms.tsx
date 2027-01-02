import { Link } from '@tanstack/react-router';
import { useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import {
  useOrganizationOptions,
  useSaveBranch,
  useSaveCompany,
  useSaveLocation,
  useSaveWarehouse,
  warehouseTypes,
  type Branch,
  type Company,
  type Location,
  type Warehouse,
} from './api';
import { CompanyFiscalData } from './CompanyFiscalData';
import { hasRequiredValues, readFiscalValues, writeFiscalValues } from './company-fiscal-data';
import { FormShell, TextField } from '@/shared/ui/form-dialog';
import { useFormat } from '@/shared/i18n/useFormat';
import { useOrgContext } from '@/shared/layout/org';
import { ErrorState } from '@/shared/ui/ErrorState';
import { CheckboxField, Field } from '@/shared/ui/field';
import { NativeSelect } from '@/shared/ui/input';
import { Spinner } from '@/shared/ui/misc';
import { TimeZoneSelect } from '@/shared/ui/regional-selects';
import { toast } from '@/shared/ui/toast-store';

const orNull = (value: string) => value.trim() || null;

function useSaved(onDone: () => void) {
  const { t } = useTranslation('organization');
  return (name: string) => ({
    onSuccess: () => {
      toast({ variant: 'success', title: t('saved', { name }) });
      onDone();
    },
  });
}

export function CompanyForm({ existing, onDone }: { existing: Company | null; onDone: () => void }) {
  const { t } = useTranslation('organization');
  const { locale } = useFormat();
  const options = useOrganizationOptions();
  const save = useSaveCompany();
  const saved = useSaved(onDone);
  const [form, setForm] = useState({
    legalName: existing?.legalName ?? '',
    countryCode: existing?.countryCode ?? '',
    baseCurrency: existing?.baseCurrency ?? '',
    taxIdType: existing?.taxIdType ?? '',
    taxId: existing?.taxId ?? '',
    taxIdCheckDigit: existing?.taxIdCheckDigit ?? '',
    localization: existing?.localizationPackage ? `${existing.localizationPackage}@${existing.localizationVersion ?? ''}` : '',
    isActive: existing?.isActive ?? true,
  });
  const [fiscal, setFiscal] = useState(() => readFiscalValues(existing?.ext));
  const set = (change: Partial<typeof form>) => setForm({ ...form, ...change });
  const countries = useMemo(() => {
    const names = new Intl.DisplayNames([locale], { type: 'region' });
    return (options.data?.countries ?? [])
      .map((code) => ({ code, name: names.of(code) ?? code }))
      .sort((a, b) => a.name.localeCompare(b.name, locale));
  }, [options.data, locale]);

  if (options.isPending) return <Spinner label={t('common:table.loading')} />;
  if (options.isError) return <ErrorState error={options.error} onRetry={() => void options.refetch()} />;
  if (options.data.currencies.length === 0 && !existing) {
    return (
      <p className="text-sm">
        {t('companies.needCurrency')}{' '}
        <Link to="/admin/currencies" className="font-medium text-primary hover:underline">
          {t('companies.goToCurrencies')}
        </Link>
      </p>
    );
  }

  // Lo que ya tenía se sigue viendo aunque después se haya deshabilitado.
  const currencies = [...new Set([...options.data.currencies, ...(existing ? [existing.baseCurrency] : [])])];
  const packages = [
    ...new Set([
      ...options.data.localizationPackages.filter((p) => p.country === form.countryCode).map((p) => `${p.code}@${p.version}`),
      ...(form.localization ? [form.localization] : []),
    ]),
  ];
  const [localizationPackage, localizationVersion] = form.localization ? form.localization.split('@') : [];
  const selected = options.data.localizationPackages.find((p) => `${p.code}@${p.version}` === form.localization);
  const attributes = selected?.companyAttributes ?? [];
  const taxIdTypes = selected?.taxIdTypes ?? [];
  const taxIdHelp = taxIdTypes.find((type) => type.code === form.taxIdType)?.help ?? undefined;
  // Con una versión anterior de los datos se conservan tal cual: la instalada puede pedir otros. Sin paquete no hay ninguno.
  const keptExt = form.localization ? (existing?.ext ?? null) : null;
  const { localization: _, ...values } = form;
  return (
    <FormShell
      error={save.error}
      disabled={save.isPending || !form.legalName.trim() || !form.countryCode || !form.baseCurrency || !hasRequiredValues(attributes, fiscal)}
      onSubmit={() =>
        save.mutate(
          {
            id: existing?.id ?? null,
            ...values,
            taxIdType: orNull(form.taxIdType),
            taxId: orNull(form.taxId),
            taxIdCheckDigit: orNull(form.taxIdCheckDigit),
            localizationPackage: localizationPackage ?? null,
            localizationVersion: localizationVersion ?? null,
            ext: selected ? writeFiscalValues(attributes, fiscal) : keptExt,
            rowVersion: existing?.rowVersion ?? null,
          },
          saved(form.legalName.trim()),
        )
      }
    >
      <TextField label={t('companies.legalName')} required maxLength={200} value={form.legalName} onChange={(legalName) => set({ legalName })} />
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label={t('companies.country')}>
          {(c) => (
            <NativeSelect {...c} required value={form.countryCode} onChange={(e) => set({ countryCode: e.target.value, localization: '' })}>
              <option value="">{t('choose')}</option>
              {countries.map(({ code, name }) => (
                <option key={code} value={code}>
                  {name}
                </option>
              ))}
            </NativeSelect>
          )}
        </Field>
        <Field label={t('companies.baseCurrency')}>
          {(c) => (
            <NativeSelect {...c} required value={form.baseCurrency} onChange={(e) => set({ baseCurrency: e.target.value })}>
              <option value="">{t('choose')}</option>
              {currencies.map((code) => (
                <option key={code} value={code}>
                  {code}
                </option>
              ))}
            </NativeSelect>
          )}
        </Field>
      </div>
      <Field label={t('companies.localization')} help={t('companies.localizationHelp')}>
        {(c) => (
          <NativeSelect {...c} value={form.localization} onChange={(e) => set({ localization: e.target.value })}>
            <option value="">{t('companies.noLocalization')}</option>
            {packages.map((value) => (
              <option key={value} value={value}>
                {value.replace('@', ' ')}
              </option>
            ))}
          </NativeSelect>
        )}
      </Field>
      <div className="grid gap-4 sm:grid-cols-3">
        {taxIdTypes.length > 0 ? (
          <Field label={t('companies.taxIdType')}>
            {(c) => (
              <NativeSelect {...c} value={form.taxIdType} onChange={(e) => set({ taxIdType: e.target.value })}>
                <option value="">{t('choose')}</option>
                {taxIdTypes.map((type) => (
                  <option key={type.code} value={type.code}>
                    {type.name}
                  </option>
                ))}
                {form.taxIdType && taxIdTypes.every((type) => type.code !== form.taxIdType) ? (
                  <option value={form.taxIdType}>{form.taxIdType}</option>
                ) : null}
              </NativeSelect>
            )}
          </Field>
        ) : (
          <TextField label={t('companies.taxIdType')} maxLength={20} value={form.taxIdType} onChange={(taxIdType) => set({ taxIdType })} />
        )}
        <TextField label={t('companies.taxId')} help={taxIdHelp} maxLength={50} value={form.taxId} onChange={(taxId) => set({ taxId })} />
        <TextField
          label={t('companies.checkDigit')}
          maxLength={5}
          value={form.taxIdCheckDigit}
          onChange={(taxIdCheckDigit) => set({ taxIdCheckDigit })}
        />
      </div>
      {attributes.length > 0 ? <CompanyFiscalData attributes={attributes} values={fiscal} onChange={setFiscal} /> : null}
      <CheckboxField label={t('active')} help={t('companies.activeHelp')} checked={form.isActive} onChange={(isActive) => set({ isActive })} />
    </FormShell>
  );
}

export function BranchForm({ existing, companyId, onDone }: { existing: Branch | null; companyId: string; onDone: () => void }) {
  const { t } = useTranslation('organization');
  const { timeZone } = useFormat();
  const companies = useOrgContext().data?.companies ?? [];
  const save = useSaveBranch();
  const saved = useSaved(onDone);
  const [form, setForm] = useState({
    companyId: existing?.companyId ?? companyId,
    code: existing?.code ?? '',
    name: existing?.name ?? '',
    address: existing?.address ?? '',
    municipalityCode: existing?.municipalityCode ?? '',
    timeZone: existing?.timeZone ?? timeZone,
    isActive: existing?.isActive ?? true,
  });
  const set = (change: Partial<typeof form>) => setForm({ ...form, ...change });
  return (
    <FormShell
      error={save.error}
      disabled={save.isPending || !form.companyId || !form.code.trim() || !form.name.trim()}
      onSubmit={() =>
        save.mutate(
          {
            id: existing?.id ?? null,
            ...form,
            address: orNull(form.address),
            municipalityCode: orNull(form.municipalityCode),
            rowVersion: existing?.rowVersion ?? null,
          },
          saved(form.name.trim()),
        )
      }
    >
      <Field label={t('branches.company')}>
        {(c) => (
          <NativeSelect {...c} required disabled={existing !== null} value={form.companyId} onChange={(e) => set({ companyId: e.target.value })}>
            <option value="">{t('choose')}</option>
            {companies
              .filter((company) => company.isActive || company.id === form.companyId)
              .map((company) => (
                <option key={company.id} value={company.id}>
                  {company.legalName}
                </option>
              ))}
          </NativeSelect>
        )}
      </Field>
      <div className="grid gap-4 sm:grid-cols-[1fr_2fr]">
        <TextField label={t('code')} required maxLength={20} value={form.code} onChange={(code) => set({ code })} />
        <TextField label={t('name')} required maxLength={100} value={form.name} onChange={(name) => set({ name })} />
      </div>
      <TextField label={t('branches.address')} maxLength={300} value={form.address} onChange={(address) => set({ address })} />
      <TextField
        label={t('branches.municipality')}
        help={t('branches.municipalityHelp')}
        maxLength={20}
        value={form.municipalityCode}
        onChange={(municipalityCode) => set({ municipalityCode })}
      />
      <Field label={t('branches.timeZone')} help={t('branches.timeZoneHelp')}>
        {(c) => <TimeZoneSelect {...c} value={form.timeZone} onChange={(value) => set({ timeZone: value })} />}
      </Field>
      <CheckboxField label={t('active')} help={t('branches.activeHelp')} checked={form.isActive} onChange={(isActive) => set({ isActive })} />
    </FormShell>
  );
}

/** Sucursales activas, con su empresa cuando hay varias. */
export function BranchSelect({
  value,
  onChange,
  all,
  ...props
}: {
  id: string;
  value: string;
  disabled?: boolean;
  /** Texto de la opción vacía. */
  all: string;
  onChange: (branchId: string) => void;
}) {
  const context = useOrgContext().data;
  const several = (context?.companies.length ?? 0) > 1;
  return (
    <NativeSelect {...props} value={value} onChange={(e) => onChange(e.target.value)}>
      <option value="">{all}</option>
      {context?.branches
        .filter((b) => b.isActive || b.id === value)
        .map((b) => (
          <option key={b.id} value={b.id}>
            {several ? `${context.companies.find((c) => c.id === b.companyId)?.legalName ?? ''} · ${b.name}` : b.name}
          </option>
        ))}
    </NativeSelect>
  );
}

export function WarehouseForm({ existing, branchId, onDone }: { existing: Warehouse | null; branchId: string; onDone: () => void }) {
  const { t } = useTranslation('organization');
  const save = useSaveWarehouse();
  const saved = useSaved(onDone);
  const [form, setForm] = useState({
    branchId: existing?.branchId ?? branchId,
    code: existing?.code ?? '',
    name: existing?.name ?? '',
    type: existing?.type ?? warehouseTypes[0],
    allowsNegativeStock: existing?.allowsNegativeStock ?? false,
    isActive: existing?.isActive ?? true,
  });
  const set = (change: Partial<typeof form>) => setForm({ ...form, ...change });
  return (
    <FormShell
      error={save.error}
      disabled={save.isPending || !form.branchId || !form.code.trim() || !form.name.trim()}
      onSubmit={() => save.mutate({ id: existing?.id ?? null, ...form, rowVersion: existing?.rowVersion ?? null }, saved(form.name.trim()))}
    >
      <Field label={t('warehouses.branch')}>
        {(c) => (
          <BranchSelect {...c} disabled={existing !== null} all={t('choose')} value={form.branchId} onChange={(value) => set({ branchId: value })} />
        )}
      </Field>
      <div className="grid gap-4 sm:grid-cols-[1fr_2fr]">
        <TextField label={t('code')} required maxLength={20} value={form.code} onChange={(code) => set({ code })} />
        <TextField label={t('name')} required maxLength={100} value={form.name} onChange={(name) => set({ name })} />
      </div>
      <Field label={t('warehouses.type')} help={t(`warehouses.typeHelp.${form.type}`)}>
        {(c) => (
          <NativeSelect {...c} value={form.type} onChange={(e) => set({ type: e.target.value })}>
            {warehouseTypes.map((type) => (
              <option key={type} value={type}>
                {t(`warehouses.types.${type}`)}
              </option>
            ))}
          </NativeSelect>
        )}
      </Field>
      <CheckboxField
        label={t('warehouses.negative')}
        help={t('warehouses.negativeHelp')}
        checked={form.allowsNegativeStock}
        onChange={(allowsNegativeStock) => set({ allowsNegativeStock })}
      />
      <CheckboxField label={t('active')} help={t('warehouses.activeHelp')} checked={form.isActive} onChange={(isActive) => set({ isActive })} />
    </FormShell>
  );
}

/** Crea dentro de `parentId` o cambia el código, el nombre y el estado. */
export function LocationForm({
  warehouseId,
  existing,
  parentId,
  onDone,
}: {
  warehouseId: string;
  existing: Location | null;
  parentId: string | null;
  onDone: () => void;
}) {
  const { t } = useTranslation('organization');
  const save = useSaveLocation();
  const saved = useSaved(onDone);
  const [form, setForm] = useState({ code: existing?.code ?? '', name: existing?.name ?? '', isActive: existing?.isActive ?? true });
  const set = (change: Partial<typeof form>) => setForm({ ...form, ...change });
  return (
    <FormShell
      error={save.error}
      disabled={save.isPending || !form.code.trim() || !form.name.trim()}
      onSubmit={() =>
        save.mutate(
          { id: existing?.id ?? null, warehouseId, parentId, ...form, rowVersion: existing?.rowVersion ?? null },
          saved(form.name.trim()),
        )
      }
    >
      <TextField label={t('code')} help={t('locations.codeHelp')} required maxLength={20} value={form.code} onChange={(code) => set({ code })} />
      <TextField label={t('name')} required maxLength={100} value={form.name} onChange={(name) => set({ name })} />
      <CheckboxField label={t('active')} help={t('locations.activeHelp')} checked={form.isActive} onChange={(isActive) => set({ isActive })} />
    </FormShell>
  );
}
