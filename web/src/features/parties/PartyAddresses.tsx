import { Pencil, Plus } from 'lucide-react';
import { useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { permissions, useSaveAddress, type PartyAddress } from './api';
import { ItemList } from './ItemList';
import { orNull } from '@/shared/lib/text';
import { useOrganizationOptions } from '@/features/organization/api';
import { usePermissions } from '@/shared/auth/me';
import { useFormat } from '@/shared/i18n/useFormat';
import { Button } from '@/shared/ui/button';
import { ErrorState } from '@/shared/ui/ErrorState';
import { CheckboxField, Field } from '@/shared/ui/field';
import { FormDialog, FormShell, TextField } from '@/shared/ui/form-dialog';
import { NativeSelect } from '@/shared/ui/input';
import { Spinner } from '@/shared/ui/misc';
import { toast } from '@/shared/ui/toast-store';

export function PartyAddresses({ partyId, addresses }: { partyId: string; addresses: PartyAddress[] }) {
  const { t } = useTranslation('parties');
  const { locale } = useFormat();
  const canManage = usePermissions()(permissions.manage);
  const [editing, setEditing] = useState<PartyAddress | 'new' | null>(null);
  const existing = editing === 'new' ? null : editing;
  const countries = useMemo(() => new Intl.DisplayNames([locale], { type: 'region' }), [locale]);
  return (
    <>
      {canManage ? (
        <Button className="mb-4" onClick={() => setEditing('new')}>
          <Plus aria-hidden />
          {t('addresses.new')}
        </Button>
      ) : null}
      <ItemList
        label={t('tabs.addresses')}
        empty={t('addresses.empty')}
        items={addresses}
        render={(address) => (
          <>
            <p>{address.line}</p>
            <p className="text-muted-foreground">
              {[address.municipalityName ?? address.municipalityCode, address.postalCode, countries.of(address.countryCode)]
                .filter(Boolean)
                .join(' · ')}
            </p>
          </>
        )}
        action={(address) =>
          canManage ? (
            <Button variant="ghost" size="icon" aria-label={t('edit', { name: address.name })} onClick={() => setEditing(address)}>
              <Pencil aria-hidden />
            </Button>
          ) : null
        }
      />
      <FormDialog
        open={editing !== null}
        title={existing ? t('edit', { name: existing.name }) : t('addresses.new')}
        description={t('addresses.formDescription')}
        onClose={() => setEditing(null)}
      >
        <AddressForm partyId={partyId} existing={existing} others={addresses} countries={countries} onDone={() => setEditing(null)} />
      </FormDialog>
    </>
  );
}

function AddressForm({
  partyId,
  existing,
  others,
  countries,
  onDone,
}: {
  partyId: string;
  existing: PartyAddress | null;
  others: PartyAddress[];
  countries: Intl.DisplayNames;
  onDone: () => void;
}) {
  const { t } = useTranslation('parties');
  const { locale } = useFormat();
  const options = useOrganizationOptions();
  const save = useSaveAddress(partyId);
  const [form, setForm] = useState({
    name: existing?.name ?? '',
    line: existing?.line ?? '',
    countryCode: existing?.countryCode ?? others[0]?.countryCode ?? '',
    municipalityCode: existing?.municipalityCode ?? '',
    postalCode: existing?.postalCode ?? '',
    isPrimary: existing?.isPrimary ?? others.length === 0,
    isActive: existing?.isActive ?? true,
  });
  const set = (change: Partial<typeof form>) => setForm({ ...form, ...change });
  if (options.isPending) return <Spinner label={t('common:table.loading')} />;
  if (options.isError) return <ErrorState error={options.error} onRetry={() => void options.refetch()} />;
  const names = options.data.countries
    .map((code) => ({ code, name: countries.of(code) ?? code }))
    .sort((a, b) => a.name.localeCompare(b.name, locale));
  return (
    <FormShell
      error={save.error}
      disabled={save.isPending || !form.name.trim() || !form.line.trim() || !form.countryCode}
      onSubmit={() =>
        save.mutate(
          {
            id: existing?.id ?? null,
            ...form,
            municipalityCode: orNull(form.municipalityCode),
            postalCode: orNull(form.postalCode),
            rowVersion: existing?.rowVersion ?? null,
          },
          {
            onSuccess: () => {
              toast({ variant: 'success', title: t('saved', { name: form.name.trim() }) });
              onDone();
            },
          },
        )
      }
    >
      <TextField label={t('fields.name')} help={t('addresses.nameHelp')} required maxLength={60} value={form.name} onChange={(name) => set({ name })} />
      <TextField label={t('addresses.line')} required maxLength={300} value={form.line} onChange={(line) => set({ line })} />
      <Field label={t('addresses.country')}>
        {(c) => (
          <NativeSelect {...c} required value={form.countryCode} onChange={(e) => set({ countryCode: e.target.value, municipalityCode: '' })}>
            <option value="">{t('choose')}</option>
            {names.map(({ code, name }) => (
              <option key={code} value={code}>
                {name}
              </option>
            ))}
          </NativeSelect>
        )}
      </Field>
      <div className="grid gap-4 sm:grid-cols-2">
        <TextField
          label={t('addresses.municipalityCode')}
          help={t('addresses.municipalityHelp')}
          maxLength={20}
          value={form.municipalityCode}
          onChange={(municipalityCode) => set({ municipalityCode })}
        />
        <TextField label={t('addresses.postalCode')} maxLength={20} value={form.postalCode} onChange={(postalCode) => set({ postalCode })} />
      </div>
      <CheckboxField label={t('primary')} help={t('addresses.primaryHelp')} checked={form.isPrimary} onChange={(isPrimary) => set({ isPrimary })} />
      <CheckboxField label={t('status.active')} help={t('itemActiveHelp')} checked={form.isActive} onChange={(isActive) => set({ isActive })} />
    </FormShell>
  );
}
