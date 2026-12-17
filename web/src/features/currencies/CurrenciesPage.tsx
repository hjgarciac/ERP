import { Pencil, Plus } from 'lucide-react';
import { useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import {
  permissions,
  roundings,
  useCurrencies,
  useRateTypes,
  useSaveCurrency,
  useSaveRateType,
  type Currency,
  type RateType,
} from './api';
import { useCurrencyText } from './useCurrencyText';
import { fieldErrorMessage } from '@/shared/api/queryClient';
import { usePermissions } from '@/shared/auth/me';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { Button } from '@/shared/ui/button';
import { Dialog, DialogClose, DialogContent, DialogDescription, DialogTitle } from '@/shared/ui/dialog';
import { ErrorState } from '@/shared/ui/ErrorState';
import { CheckboxField, Field } from '@/shared/ui/field';
import { Input, NativeSelect } from '@/shared/ui/input';
import { Badge, Card, PageHeader, Spinner } from '@/shared/ui/misc';
import { toast } from '@/shared/ui/toast-store';

const cell = 'border-b border-border px-3 py-2 text-left';

/** Monedas que usa la empresa y tipos de tasa. */
export function CurrenciesPage() {
  const { t } = useTranslation('currencies');
  const text = useCurrencyText();
  const can = usePermissions();
  const canManage = can(permissions.settingsManage);
  const currencies = useCurrencies();
  const [editing, setEditing] = useState<Currency | 'new' | null>(null);
  usePageTitle(t('settings.title'));

  return (
    <>
      <PageHeader
        title={t('settings.title')}
        description={t('settings.description')}
        actions={
          canManage ? (
            <Button onClick={() => setEditing('new')}>
              <Plus aria-hidden />
              {t('settings.enable')}
            </Button>
          ) : null
        }
      />
      {currencies.isError ? <ErrorState error={currencies.error} onRetry={() => void currencies.refetch()} /> : null}
      {currencies.isPending ? <Spinner label={t('common:table.loading')} /> : null}
      {currencies.data ? (
        <Card className="overflow-x-auto p-0">
          <table className="w-full border-collapse text-sm">
            <caption className="sr-only">{t('settings.title')}</caption>
            <thead>
              <tr>
                {['currency', 'decimals', 'rounding', 'status'].map((column) => (
                  <th key={column} scope="col" className={`${cell} font-medium text-muted-foreground`}>
                    {t(`settings.${column}`)}
                  </th>
                ))}
                {canManage ? <th className={`${cell} font-medium text-muted-foreground`}>{t('settings.actions')}</th> : null}
              </tr>
            </thead>
            <tbody>
              {currencies.data.items.map((currency) => (
                <tr key={currency.code}>
                  <th scope="row" className={`${cell} font-medium`}>
                    {text.currency(currency.code)}
                  </th>
                  <td className={cell}>{currency.decimalPlaces}</td>
                  <td className={cell}>{t(`roundings.${currency.rounding}`)}</td>
                  <td className={cell}>
                    <Badge>{t(currency.isActive ? 'settings.active' : 'settings.inactive')}</Badge>
                  </td>
                  {canManage ? (
                    <td className={cell}>
                      <Button
                        variant="ghost"
                        size="icon"
                        aria-label={t('settings.edit', { code: currency.code })}
                        onClick={() => setEditing(currency)}
                      >
                        <Pencil aria-hidden />
                      </Button>
                    </td>
                  ) : null}
                </tr>
              ))}
              {currencies.data.items.length === 0 ? (
                <tr>
                  <td colSpan={5} className="px-3 py-6 text-center text-muted-foreground">
                    {t('settings.empty')}
                  </td>
                </tr>
              ) : null}
            </tbody>
          </table>
        </Card>
      ) : null}
      {can(permissions.ratesRead) ? <RateTypes canManage={canManage} /> : null}
      <Dialog open={editing !== null} onOpenChange={() => setEditing(null)}>
        <DialogContent>
          <DialogTitle>{editing === 'new' ? t('settings.enable') : t('settings.edit', { code: editing?.code ?? '' })}</DialogTitle>
          <DialogDescription className="mt-1 mb-4">{t('settings.formDescription')}</DialogDescription>
          {editing && currencies.data ? (
            <CurrencyForm
              existing={editing === 'new' ? null : editing}
              catalog={currencies.data.catalog.filter((c) => editing !== 'new' || !currencies.data.items.some((i) => i.code === c.code))}
              onDone={() => setEditing(null)}
            />
          ) : null}
        </DialogContent>
      </Dialog>
    </>
  );
}

function CurrencyForm({
  existing,
  catalog,
  onDone,
}: {
  existing: Currency | null;
  catalog: { code: string; decimalPlaces: number | string }[];
  onDone: () => void;
}) {
  const { t } = useTranslation('currencies');
  const text = useCurrencyText();
  const save = useSaveCurrency();
  const [form, setForm] = useState({
    code: existing?.code ?? '',
    decimalPlaces: String(existing?.decimalPlaces ?? ''),
    rounding: existing?.rounding ?? roundings[0],
    isActive: existing?.isActive ?? true,
  });
  const maximum = Number(catalog.find((c) => c.code === form.code)?.decimalPlaces ?? 4);
  const submit = (event: FormEvent) => {
    event.preventDefault();
    if (save.isPending || !form.code) return;
    save.mutate(
      {
        code: form.code,
        decimalPlaces: form.decimalPlaces === '' ? null : Number(form.decimalPlaces),
        rounding: form.rounding,
        isActive: form.isActive,
        rowVersion: existing?.rowVersion ?? null,
      },
      {
        onSuccess: () => {
          toast({ variant: 'success', title: t('settings.saved', { code: form.code }) });
          onDone();
        },
      },
    );
  };
  return (
    <form noValidate onSubmit={submit} className="space-y-4">
      {save.error ? <ErrorState error={save.error} /> : null}
      <Field label={t('settings.currency')}>
        {(c) => (
          <NativeSelect
            {...c}
            required
            disabled={existing !== null}
            value={form.code}
            onChange={(e) =>
              setForm({
                ...form,
                code: e.target.value,
                decimalPlaces: String(catalog.find((i) => i.code === e.target.value)?.decimalPlaces ?? ''),
              })
            }
          >
            <option value="">{t('settings.choose')}</option>
            {catalog.map(({ code }) => (
              <option key={code} value={code}>
                {text.currency(code)}
              </option>
            ))}
          </NativeSelect>
        )}
      </Field>
      <Field label={t('settings.decimals')} help={t('settings.decimalsHelp')}>
        {(c) => (
          <NativeSelect {...c} value={form.decimalPlaces} onChange={(e) => setForm({ ...form, decimalPlaces: e.target.value })}>
            {Array.from({ length: maximum + 1 }, (_, i) => (
              <option key={i} value={i}>
                {i}
              </option>
            ))}
          </NativeSelect>
        )}
      </Field>
      <Field label={t('settings.rounding')} help={t('settings.roundingHelp')}>
        {(c) => (
          <NativeSelect {...c} value={form.rounding} onChange={(e) => setForm({ ...form, rounding: e.target.value })}>
            {roundings.map((rounding) => (
              <option key={rounding} value={rounding}>
                {t(`roundings.${rounding}`)}
              </option>
            ))}
          </NativeSelect>
        )}
      </Field>
      {existing ? (
        <CheckboxField
          label={t('settings.activeField')}
          help={t('settings.activeHelp')}
          checked={form.isActive}
          onChange={(isActive) => setForm({ ...form, isActive })}
        />
      ) : null}
      <FormActions disabled={save.isPending || !form.code} />
    </form>
  );
}

function RateTypes({ canManage }: { canManage: boolean }) {
  const { t } = useTranslation('currencies');
  const text = useCurrencyText();
  const types = useRateTypes();
  const [editing, setEditing] = useState<RateType | 'new' | null>(null);
  return (
    <section aria-labelledby="rate-types" className="mt-8">
      <div className="mb-4 flex flex-wrap items-end justify-between gap-4">
        <div>
          <h2 id="rate-types" className="text-lg font-semibold">
            {t('types.title')}
          </h2>
          <p className="mt-1 text-sm text-muted-foreground">{t('types.description')}</p>
        </div>
        {canManage ? (
          <Button variant="outline" onClick={() => setEditing('new')}>
            <Plus aria-hidden />
            {t('types.new')}
          </Button>
        ) : null}
      </div>
      {types.isError ? <ErrorState error={types.error} onRetry={() => void types.refetch()} /> : null}
      <ul className="divide-y divide-border rounded-lg border border-border bg-card">
        {types.data?.items.map((type) => (
          <li key={type.code} className="flex items-center justify-between gap-4 px-4 py-2 text-sm">
            <div>
              <p className="font-medium">{text.rateType(type.code, types.data.items)}</p>
              <p className="text-muted-foreground">
                {type.providerCode ? t('types.automatic', { provider: text.provider(type.providerCode) }) : t('types.manual')}
              </p>
            </div>
            {canManage ? (
              <Button
                variant="ghost"
                size="icon"
                aria-label={t('types.edit', { name: text.rateType(type.code, types.data.items) })}
                onClick={() => setEditing(type)}
              >
                <Pencil aria-hidden />
              </Button>
            ) : null}
          </li>
        ))}
      </ul>
      <Dialog open={editing !== null} onOpenChange={() => setEditing(null)}>
        <DialogContent>
          <DialogTitle>
            {editing === 'new' ? t('types.new') : t('types.edit', { name: editing ? text.rateType(editing.code, types.data?.items) : '' })}
          </DialogTitle>
          <DialogDescription className="mt-1 mb-4">{t('types.formDescription')}</DialogDescription>
          {editing && types.data ? (
            <RateTypeForm existing={editing === 'new' ? null : editing} providers={types.data.providers} onDone={() => setEditing(null)} />
          ) : null}
        </DialogContent>
      </Dialog>
    </section>
  );
}

function RateTypeForm({ existing, providers, onDone }: { existing: RateType | null; providers: string[]; onDone: () => void }) {
  const { t } = useTranslation('currencies');
  const text = useCurrencyText();
  const save = useSaveRateType();
  const [form, setForm] = useState({ code: existing?.code ?? '', name: existing?.name ?? '', providerCode: existing?.providerCode ?? '' });
  const isStandard = existing !== null && existing.name === null;
  // Una fuente ya elegida se sigue viendo aunque su paquete no esté instalado.
  const options = form.providerCode && !providers.includes(form.providerCode) ? [...providers, form.providerCode] : providers;
  const submit = (event: FormEvent) => {
    event.preventDefault();
    if (save.isPending || !form.code.trim()) return;
    save.mutate(
      {
        code: form.code.trim(),
        name: isStandard ? null : form.name,
        providerCode: form.providerCode || null,
        rowVersion: existing?.rowVersion ?? null,
      },
      {
        onSuccess: () => {
          toast({ variant: 'success', title: t('types.saved') });
          onDone();
        },
      },
    );
  };
  const nameError = fieldErrorMessage(save.error, 'name');
  return (
    <form noValidate onSubmit={submit} className="space-y-4">
      {save.error && !nameError ? <ErrorState error={save.error} /> : null}
      {isStandard ? null : (
        <>
          <Field label={t('types.name')} error={nameError}>
            {(c) => <Input {...c} required maxLength={100} autoComplete="off" value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} />}
          </Field>
          <Field label={t('types.code')} help={t('types.codeHelp')}>
            {(c) => (
              <Input
                {...c}
                required
                maxLength={30}
                autoComplete="off"
                disabled={existing !== null}
                value={form.code}
                onChange={(e) => setForm({ ...form, code: e.target.value })}
              />
            )}
          </Field>
        </>
      )}
      <Field label={t('types.provider')} help={t('types.providerHelp')}>
        {(c) => (
          <NativeSelect {...c} value={form.providerCode} onChange={(e) => setForm({ ...form, providerCode: e.target.value })}>
            <option value="">{t('types.manual')}</option>
            {options.map((code) => (
              <option key={code} value={code}>
                {text.provider(code)}
              </option>
            ))}
          </NativeSelect>
        )}
      </Field>
      <FormActions disabled={save.isPending || !form.code.trim()} />
    </form>
  );
}

function FormActions({ disabled }: { disabled: boolean }) {
  const { t } = useTranslation();
  return (
    <div className="flex justify-end gap-2 pt-2">
      <DialogClose asChild>
        <Button variant="outline">{t('actions.cancel')}</Button>
      </DialogClose>
      <Button type="submit" disabled={disabled}>
        {t('actions.save')}
      </Button>
    </div>
  );
}
