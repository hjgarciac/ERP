import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { permissions, usePartyOptions, useSalespeople, useSaveRole, type Party, type PartyOptions, type PartyRole } from './api';
import { Row } from '@/shared/ui/row';
import { usePermissions } from '@/shared/auth/me';
import { useFormat } from '@/shared/i18n/useFormat';
import { Button } from '@/shared/ui/button';
import { ErrorState } from '@/shared/ui/ErrorState';
import { CheckboxField, Field } from '@/shared/ui/field';
import { FormDialog, FormShell, TextField } from '@/shared/ui/form-dialog';
import { NativeSelect } from '@/shared/ui/input';
import { Badge, Card, Spinner } from '@/shared/ui/misc';
import { toast } from '@/shared/ui/toast-store';

const hasPaymentTerm = (role: string) => role === 'customer' || role === 'supplier';

export function PartyRoles({ party, roles }: { party: Party; roles: PartyRole[] }) {
  const { t } = useTranslation('parties');
  const canManage = usePermissions()(permissions.manage);
  const options = usePartyOptions();
  const [editing, setEditing] = useState<string | null>(null);
  if (options.isPending) return <Spinner label={t('common:table.loading')} />;
  if (options.isError) return <ErrorState error={options.error} onRetry={() => void options.refetch()} />;

  const nameOf = (role: string) => t(`roles.names.${role}`, { defaultValue: role });
  return (
    <>
      <ul className="grid gap-4 lg:grid-cols-2">
        {options.data.roles.map((name) => {
          const role = roles.find((r) => r.role === name);
          return (
            <li key={name}>
              <Card aria-label={nameOf(name)} className="h-full">
                <div className="flex items-center justify-between gap-2">
                  <div className="flex items-center gap-2">
                    <h2 className="font-semibold">{nameOf(name)}</h2>
                    {role ? <Badge>{t(role.isActive ? 'status.active' : 'status.inactive')}</Badge> : null}
                  </div>
                  {canManage ? (
                    <Button
                      variant="outline"
                      size="sm"
                      aria-label={t(role ? 'roles.editNamed' : 'roles.assignNamed', { role: nameOf(name) })}
                      onClick={() => setEditing(name)}
                    >
                      {t(role ? 'change' : 'roles.assign')}
                    </Button>
                  ) : null}
                </div>
                {role ? <Conditions role={role} options={options.data} /> : <p className="mt-2 text-sm text-muted-foreground">{t('roles.none')}</p>}
              </Card>
            </li>
          );
        })}
      </ul>
      <FormDialog
        open={editing !== null}
        title={editing ? nameOf(editing) : ''}
        description={t('roles.formDescription', { name: party.displayName })}
        onClose={() => setEditing(null)}
      >
        {editing ? (
          <RoleForm
            party={party}
            name={editing}
            existing={roles.find((r) => r.role === editing) ?? null}
            options={options.data}
            onDone={() => setEditing(null)}
          />
        ) : null}
      </FormDialog>
    </>
  );
}

function Conditions({ role, options }: { role: PartyRole; options: PartyOptions }) {
  const { t } = useTranslation('parties');
  const format = useFormat();
  if (!hasPaymentTerm(role.role)) return null;
  const money = (amount: number | string | null) =>
    amount !== null && role.creditCurrency ? format.money(amount, role.creditCurrency) : '—';
  return (
    <dl className="mt-3 grid grid-cols-[auto_1fr] gap-x-6 gap-y-2 text-sm">
      <Row label={t('roles.paymentTerm')}>
        {role.paymentTermDays === null
          ? '—'
          : Number(role.paymentTermDays) === 0
            ? t('roles.cash')
            : t('roles.days', { count: Number(role.paymentTermDays) })}
      </Row>
      {role.role === 'customer' ? (
        <>
          <Row label={t('roles.priceList')}>{options.priceLists.find((l) => l.id === role.priceListId)?.name ?? '—'}</Row>
          <Row label={t('roles.salesperson')}>{role.salespersonName ?? '—'}</Row>
          <Row label={t('roles.creditLimit')}>{role.creditLimit === null ? t('roles.noLimit') : money(role.creditLimit)}</Row>
          {role.creditLimit === null ? null : (
            <>
              <Row label={t('roles.creditUsed')}>{money(role.creditUsed)}</Row>
              <Row label={t('roles.creditAvailable')}>
                <span className={Number(role.creditAvailable) < 0 ? 'font-medium text-destructive' : 'font-medium'}>
                  {money(role.creditAvailable)}
                </span>
              </Row>
            </>
          )}
        </>
      ) : null}
    </dl>
  );
}

function RoleForm({
  party,
  name,
  existing,
  options,
  onDone,
}: {
  party: Party;
  name: string;
  existing: PartyRole | null;
  options: PartyOptions;
  onDone: () => void;
}) {
  const { t } = useTranslation('parties');
  const canSetCredit = usePermissions()(permissions.creditManage);
  const save = useSaveRole(party.id);
  const isCustomer = name === 'customer';
  const salespeople = useSalespeople(isCustomer);
  const [form, setForm] = useState({
    paymentTermDays: existing?.paymentTermDays?.toString() ?? '',
    priceListId: existing?.priceListId ?? '',
    creditLimit: existing?.creditLimit?.toString() ?? '',
    creditCurrency: existing?.creditCurrency ?? '',
    salespersonId: existing?.salespersonId ?? '',
    isActive: existing?.isActive ?? true,
  });
  const set = (change: Partial<typeof form>) => setForm({ ...form, ...change });

  // Lo asignado se sigue viendo aunque ya no esté en la lista.
  const currencies = [...new Set([...options.currencies, ...(existing?.creditCurrency ? [existing.creditCurrency] : [])])];
  const creditCurrency = form.creditCurrency || (currencies[0] ?? '');
  const people = (salespeople.data ?? [])
    .filter((p) => p.companyId === null || p.companyId === party.companyId)
    .map((p) => ({ id: p.id, name: p.displayName }));
  if (existing?.salespersonId && people.every((p) => p.id !== existing.salespersonId)) {
    people.push({ id: existing.salespersonId, name: existing.salespersonName ?? '—' });
  }
  const priceLists = options.priceLists.map((l) => ({ id: l.id, name: l.name }));
  if (existing?.priceListId && priceLists.every((l) => l.id !== existing.priceListId)) {
    priceLists.push({ id: existing.priceListId, name: t('roles.unknownPriceList') });
  }

  return (
    <FormShell
      error={save.error ?? salespeople.error}
      disabled={save.isPending}
      onSubmit={() =>
        save.mutate(
          {
            role: name,
            isActive: form.isActive,
            paymentTermDays: form.paymentTermDays || null,
            priceListId: form.priceListId || null,
            creditLimit: form.creditLimit || null,
            creditCurrency: form.creditLimit ? creditCurrency : null,
            salespersonId: form.salespersonId || null,
            rowVersion: existing?.rowVersion ?? null,
          },
          {
            onSuccess: () => {
              toast({ variant: 'success', title: t('saved', { name: party.displayName }) });
              onDone();
            },
          },
        )
      }
    >
      {hasPaymentTerm(name) ? (
        <TextField
          label={t('roles.paymentTermDays')}
          help={t('roles.paymentTermHelp')}
          type="number"
          min={0}
          value={form.paymentTermDays}
          onChange={(paymentTermDays) => set({ paymentTermDays })}
        />
      ) : null}
      {isCustomer ? (
        <>
          <Field label={t('roles.priceList')} help={priceLists.length === 0 ? t('roles.noPriceLists') : undefined}>
            {(c) => (
              <NativeSelect
                {...c}
                disabled={priceLists.length === 0}
                value={form.priceListId}
                onChange={(e) => set({ priceListId: e.target.value })}
              >
                <option value="">{t('roles.noPriceList')}</option>
                {priceLists.map((list) => (
                  <option key={list.id} value={list.id}>
                    {list.name}
                  </option>
                ))}
              </NativeSelect>
            )}
          </Field>
          <Field label={t('roles.salesperson')} help={t('roles.salespersonHelp')}>
            {(c) => (
              <NativeSelect {...c} value={form.salespersonId} onChange={(e) => set({ salespersonId: e.target.value })}>
                <option value="">{t('roles.noSalesperson')}</option>
                {people.map((person) => (
                  <option key={person.id} value={person.id}>
                    {person.name}
                  </option>
                ))}
              </NativeSelect>
            )}
          </Field>
          <div className="grid gap-4 sm:grid-cols-[2fr_1fr]">
            <TextField
              label={t('roles.creditLimit')}
              help={t(canSetCredit ? 'roles.creditLimitHelp' : 'roles.creditLimitDenied')}
              type="number"
              min={0}
              step="any"
              disabled={!canSetCredit}
              value={form.creditLimit}
              onChange={(creditLimit) => set({ creditLimit })}
            />
            <Field label={t('roles.creditCurrency')}>
              {(c) => (
                <NativeSelect
                  {...c}
                  disabled={!canSetCredit || currencies.length === 0}
                  value={creditCurrency}
                  onChange={(e) => set({ creditCurrency: e.target.value })}
                >
                  {currencies.map((code) => (
                    <option key={code} value={code}>
                      {code}
                    </option>
                  ))}
                </NativeSelect>
              )}
            </Field>
          </div>
        </>
      ) : null}
      <CheckboxField label={t('status.active')} help={t('roles.activeHelp')} checked={form.isActive} onChange={(isActive) => set({ isActive })} />
    </FormShell>
  );
}
