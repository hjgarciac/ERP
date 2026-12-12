import { Plus } from 'lucide-react';
import { useState, type FormEvent, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { useTenantChange, type PlanCatalog, type TenantDetail } from './api';
import { endOfDay, startOfDay } from './dates';
import { fieldErrorMessage } from '@/shared/api/queryClient';
import { useFormat } from '@/shared/i18n/useFormat';
import { Button } from '@/shared/ui/button';
import { ConfirmDialog } from '@/shared/ui/confirm-dialog';
import { Dialog, DialogClose, DialogContent, DialogDescription, DialogTitle } from '@/shared/ui/dialog';
import { ErrorState } from '@/shared/ui/ErrorState';
import { Field } from '@/shared/ui/field';
import { Input, NativeSelect } from '@/shared/ui/input';
import { Badge, Card } from '@/shared/ui/misc';
import { toast } from '@/shared/ui/toast-store';

interface Props {
  tenant: TenantDetail;
  catalog: PlanCatalog;
}

interface Item {
  id: string;
  name: string;
  detail?: string;
  validFrom: string;
  validTo: string | null;
  status: string;
}

/** Lo que el tenant tiene además del plan: complementos y excepciones, con su vigencia. */
export function TenantExtras({ tenant, catalog }: Props) {
  const { t } = useTranslation('platform');
  return (
    <>
      <ItemsCard
        tenant={tenant}
        title={t('addOns.title')}
        addLabel={t('addOns.add')}
        endKind="endAddOn"
        items={tenant.addOns.map((a) => ({
          ...a,
          name: `${t(`plans.add_ons.${a.addOnCode}`, { defaultValue: a.addOnCode })} × ${a.quantity}`,
        }))}
        form={(close) => <AddOnForm tenant={tenant} catalog={catalog} onDone={close} />}
      />
      <ItemsCard
        tenant={tenant}
        title={t('exceptions.title')}
        addLabel={t('exceptions.add')}
        endKind="endException"
        items={tenant.exceptions.map((e) => ({
          ...e,
          name: e.moduleCode
            ? t(`plans.modules.${e.moduleCode}`, { defaultValue: e.moduleCode })
            : t(`plans.features.${e.featureCode}`, { defaultValue: e.featureCode ?? '' }),
          detail: e.reason,
        }))}
        form={(close) => <ExceptionForm tenant={tenant} catalog={catalog} onDone={close} />}
      />
    </>
  );
}

function ItemsCard({
  tenant,
  title,
  addLabel,
  endKind,
  items,
  form,
}: {
  tenant: TenantDetail;
  title: string;
  addLabel: string;
  endKind: 'endAddOn' | 'endException';
  items: Item[];
  form: (close: () => void) => ReactNode;
}) {
  const { t } = useTranslation('platform');
  const format = useFormat();
  const change = useTenantChange(tenant.id);
  const [adding, setAdding] = useState(false);
  const [ending, setEnding] = useState<Item | null>(null);
  return (
    <Card>
      <div className="mb-3 flex items-center justify-between gap-2">
        <h2 className="font-semibold">{title}</h2>
        <Button variant="outline" size="sm" onClick={() => setAdding(true)}>
          <Plus aria-hidden />
          {addLabel}
        </Button>
      </div>
      {items.length === 0 ? <p className="text-sm text-muted-foreground">{t('items.empty')}</p> : null}
      <ul className="divide-y divide-border">
        {items.map((item) => (
          <li key={item.id} className="flex items-center justify-between gap-3 py-2">
            <div className="min-w-0">
              <p className="flex flex-wrap items-center gap-2 text-sm font-medium">
                {item.name}
                <Badge>{t(`items.status.${item.status}`, { defaultValue: item.status })}</Badge>
              </p>
              <p className="text-xs text-muted-foreground">
                {format.dateTime(item.validFrom)}
                {item.validTo ? ` – ${format.dateTime(item.validTo)}` : ` · ${t('items.noEnd')}`}
              </p>
              {item.detail ? <p className="text-xs break-words text-muted-foreground">{item.detail}</p> : null}
            </div>
            {item.status === 'ended' ? null : (
              <Button
                variant="ghost"
                size="sm"
                disabled={change.isPending}
                aria-label={t('items.endLabel', { name: item.name })}
                onClick={() => setEnding(item)}
              >
                {t('items.end')}
              </Button>
            )}
          </li>
        ))}
      </ul>
      <Dialog open={adding} onOpenChange={setAdding}>
        <DialogContent className="max-h-[80vh] overflow-y-auto">
          <DialogTitle>{addLabel}</DialogTitle>
          <DialogDescription className="mt-1 mb-4">{t('items.addDescription', { tenant: tenant.name })}</DialogDescription>
          {form(() => setAdding(false))}
        </DialogContent>
      </Dialog>
      <ConfirmDialog
        open={ending !== null}
        onOpenChange={(open) => {
          if (!open) setEnding(null);
        }}
        title={t('items.endTitle', { name: ending?.name ?? '' })}
        description={t('items.endDescription')}
        destructive
        confirmLabel={t('items.end')}
        onConfirm={() => {
          if (ending) change.mutate({ kind: endKind, itemId: ending.id }, { onSuccess: () => toast({ variant: 'success', title: t('saved') }) });
        }}
      />
    </Card>
  );
}

function FormActions({ pending }: { pending: boolean }) {
  const { t } = useTranslation('platform');
  return (
    <div className="flex justify-end gap-2 pt-2">
      <DialogClose asChild>
        <Button variant="outline">{t('common:actions.cancel')}</Button>
      </DialogClose>
      <Button type="submit" disabled={pending}>
        {t('common:actions.save')}
      </Button>
    </div>
  );
}

function AddOnForm({ tenant, catalog, onDone }: Props & { onDone: () => void }) {
  const { t } = useTranslation('platform');
  const change = useTenantChange(tenant.id, true);
  const [form, setForm] = useState({ addOn: catalog.addOns[0]?.code ?? '', quantity: '1', from: '', to: '' });
  const submit = (event: FormEvent) => {
    event.preventDefault();
    if (change.isPending) return;
    change.mutate(
      {
        kind: 'addAddOn',
        body: { addOn: form.addOn, quantity: Number(form.quantity), validFrom: startOfDay(form.from), validTo: endOfDay(form.to) },
      },
      {
        onSuccess: () => {
          toast({ variant: 'success', title: t('saved') });
          onDone();
        },
      },
    );
  };
  return (
    <form noValidate onSubmit={submit} className="space-y-4">
      {change.error ? <ErrorState error={change.error} /> : null}
      <Field label={t('addOns.addOn')}>
        {(c) => (
          <NativeSelect {...c} value={form.addOn} onChange={(e) => setForm({ ...form, addOn: e.target.value })}>
            {catalog.addOns.map((a) => (
              <option key={a.code} value={a.code}>
                {t(a.nameKey)}
              </option>
            ))}
          </NativeSelect>
        )}
      </Field>
      <Field label={t('addOns.quantity')}>
        {(c) => (
          <Input {...c} type="number" min={1} step={1} value={form.quantity} onChange={(e) => setForm({ ...form, quantity: e.target.value })} />
        )}
      </Field>
      <PeriodFields from={form.from} to={form.to} onChange={(period) => setForm({ ...form, ...period })} toHelp={t('items.toOptional')} />
      <FormActions pending={change.isPending} />
    </form>
  );
}

function ExceptionForm({ tenant, catalog, onDone }: Props & { onDone: () => void }) {
  const { t } = useTranslation('platform');
  const change = useTenantChange(tenant.id, true);
  // Solo lo que aún no tiene: una excepción concede, nunca quita.
  const modules = catalog.modules.filter((m) => !tenant.modules.includes(m.code));
  const features = catalog.features.filter((f) => !tenant.features.includes(f.code));
  const first = modules[0] ? `module:${modules[0].code}` : features[0] ? `feature:${features[0].code}` : '';
  const [form, setForm] = useState({ target: first, reason: '', from: '', to: '' });
  const submit = (event: FormEvent) => {
    event.preventDefault();
    if (change.isPending) return;
    const [kind, code = ''] = form.target.split(':');
    change.mutate(
      {
        kind: 'addException',
        body: {
          module: kind === 'module' ? code : null,
          feature: kind === 'feature' ? code : null,
          reason: form.reason,
          validFrom: startOfDay(form.from),
          validTo: endOfDay(form.to),
        },
      },
      {
        onSuccess: () => {
          toast({ variant: 'success', title: t('saved') });
          onDone();
        },
      },
    );
  };
  const isFieldError = change.error !== null && Object.keys(change.error.fieldErrors).length > 0;
  return (
    <form noValidate onSubmit={submit} className="space-y-4">
      {change.error && !isFieldError ? <ErrorState error={change.error} /> : null}
      <Field label={t('exceptions.target')}>
        {(c) => (
          <NativeSelect {...c} value={form.target} onChange={(e) => setForm({ ...form, target: e.target.value })}>
            <optgroup label={t('exceptions.modules')}>
              {modules.map((m) => (
                <option key={m.code} value={`module:${m.code}`}>
                  {t(m.nameKey)}
                </option>
              ))}
            </optgroup>
            <optgroup label={t('exceptions.features')}>
              {features.map((f) => (
                <option key={f.code} value={`feature:${f.code}`}>
                  {t(f.nameKey)}
                </option>
              ))}
            </optgroup>
          </NativeSelect>
        )}
      </Field>
      <Field label={t('exceptions.reason')} help={t('exceptions.reasonHelp')} error={fieldErrorMessage(change.error, 'reason')}>
        {(c) => <Input {...c} required value={form.reason} onChange={(e) => setForm({ ...form, reason: e.target.value })} />}
      </Field>
      <PeriodFields
        from={form.from}
        to={form.to}
        onChange={(period) => setForm({ ...form, ...period })}
        toHelp={t('items.toRequired')}
        toError={fieldErrorMessage(change.error, 'validTo')}
      />
      <FormActions pending={change.isPending} />
    </form>
  );
}

function PeriodFields({
  from,
  to,
  onChange,
  toHelp,
  toError,
}: {
  from: string;
  to: string;
  onChange: (period: { from: string; to: string }) => void;
  toHelp: string;
  toError?: string | undefined;
}) {
  const { t } = useTranslation('platform');
  return (
    <div className="grid gap-4 sm:grid-cols-2">
      <Field label={t('items.from')} help={t('items.fromHelp')}>
        {(c) => <Input {...c} type="date" value={from} onChange={(e) => onChange({ from: e.target.value, to })} />}
      </Field>
      <Field label={t('items.to')} help={toHelp} error={toError}>
        {(c) => <Input {...c} type="date" value={to} onChange={(e) => onChange({ from, to: e.target.value })} />}
      </Field>
    </div>
  );
}
