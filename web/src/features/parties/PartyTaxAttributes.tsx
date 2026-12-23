import { Plus } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import {
  permissions,
  useEndTaxAttribute,
  usePartyOptions,
  useRegisterTaxAttribute,
  useTaxAttributes,
  useVoidTaxAttribute,
  type TaxAttribute,
  type TaxAttributeDefinition,
} from './api';
import { validityOn, type Validity } from '@/shared/lib/validity';
import { usePermissions } from '@/shared/auth/me';
import { todayIn } from '@/shared/i18n/today';
import { useFormat } from '@/shared/i18n/useFormat';
import { cn } from '@/shared/lib/cn';
import { Button } from '@/shared/ui/button';
import { ConfirmDialog } from '@/shared/ui/confirm-dialog';
import { ErrorState } from '@/shared/ui/ErrorState';
import { Field } from '@/shared/ui/field';
import { FormDialog, FormShell, TextField } from '@/shared/ui/form-dialog';
import { NativeSelect } from '@/shared/ui/input';
import { Badge, Card, Spinner } from '@/shared/ui/misc';
import { toast } from '@/shared/ui/toast-store';

export function PartyTaxAttributes({ partyId }: { partyId: string }) {
  const { t } = useTranslation('parties');
  const { timeZone } = useFormat();
  const canManage = usePermissions()(permissions.taxAttributesManage);
  const options = usePartyOptions();
  const history = useTaxAttributes(partyId);
  const voidAttribute = useVoidTaxAttribute(partyId);
  const [chosenDate, setChosenDate] = useState(() => todayIn(timeZone));
  // Vacía mientras se escribe: se sigue mirando hoy, sin tocar el campo.
  const date = chosenDate || todayIn(timeZone);
  const [registering, setRegistering] = useState<string | null>(null);
  const [ending, setEnding] = useState<TaxAttribute | null>(null);
  const [voiding, setVoiding] = useState<TaxAttribute | null>(null);

  if (options.isPending || history.isPending) return <Spinner label={t('common:table.loading')} />;
  if (options.isError) return <ErrorState error={options.error} onRetry={() => void options.refetch()} />;
  if (history.isError && !history.data) return <ErrorState error={history.error} onRetry={() => void history.refetch()} />;

  // Los de un paquete que ya no está instalado se siguen viendo, con su clave.
  const definitions: TaxAttributeDefinition[] = [...options.data.taxAttributes];
  for (const { key } of history.data) {
    if (definitions.every((d) => d.key !== key)) definitions.push({ key, name: key, multiple: false, options: [] });
  }
  if (definitions.length === 0) return <p className="text-sm text-muted-foreground">{t('tax.noDefinitions')}</p>;

  const valueOf = (attribute: TaxAttribute) =>
    definitions.find((d) => d.key === attribute.key)?.options.find((o) => o.value === attribute.value)?.name ?? attribute.value;
  const registered = definitions.find((d) => d.key === registering);
  return (
    <>
      <p className="mb-4 text-sm text-muted-foreground">{t('tax.description')}</p>
      <div className="mb-6 max-w-56">
        <TextField label={t('tax.onDate')} type="date" value={chosenDate} onChange={setChosenDate} />
      </div>
      <div className="grid items-start gap-4 lg:grid-cols-2">
        {definitions.map((definition) => (
          <Timeline
            key={definition.key}
            definition={definition}
            history={history.data.filter((a) => a.key === definition.key)}
            date={date}
            valueOf={valueOf}
            canManage={canManage}
            canRegister={canManage && options.data.taxAttributes.some((d) => d.key === definition.key)}
            onRegister={() => setRegistering(definition.key)}
            onEnd={setEnding}
            onVoid={setVoiding}
          />
        ))}
      </div>
      <FormDialog
        open={registered !== undefined}
        title={registered?.name ?? ''}
        description={t(registered?.multiple ? 'tax.registerAnotherDescription' : 'tax.registerDescription')}
        onClose={() => setRegistering(null)}
      >
        {registered ? <RegisterForm partyId={partyId} definition={registered} onDone={() => setRegistering(null)} /> : null}
      </FormDialog>
      <FormDialog
        open={ending !== null}
        title={t('tax.endTitle', { value: ending ? valueOf(ending) : '' })}
        description={t('tax.endDescription')}
        onClose={() => setEnding(null)}
      >
        {ending ? <EndForm partyId={partyId} attribute={ending} onDone={() => setEnding(null)} /> : null}
      </FormDialog>
      <ConfirmDialog
        open={voiding !== null}
        onOpenChange={() => setVoiding(null)}
        title={t('tax.voidTitle', { value: voiding ? valueOf(voiding) : '' })}
        description={t('tax.voidDescription')}
        confirmLabel={t('tax.void')}
        destructive
        onConfirm={() => {
          if (voiding) voidAttribute.mutate({ id: voiding.id }, { onSuccess: () => toast({ variant: 'success', title: t('tax.voided') }) });
        }}
      />
    </>
  );
}

const dots: Record<Validity, string> = {
  current: 'border-primary bg-primary',
  future: 'border-primary bg-background',
  past: 'border-border bg-muted',
  voided: 'border-border bg-background',
};

/** Los valores de un atributo, del más reciente al más antiguo, con los que rigen en la fecha elegida resaltados (uno, salvo que admita varios). */
function Timeline({
  definition,
  history,
  date,
  valueOf,
  canManage,
  canRegister,
  onRegister,
  onEnd,
  onVoid,
}: {
  definition: TaxAttributeDefinition;
  history: TaxAttribute[];
  date: string;
  valueOf: (attribute: TaxAttribute) => string;
  canManage: boolean;
  canRegister: boolean;
  onRegister: () => void;
  onEnd: (attribute: TaxAttribute) => void;
  onVoid: (attribute: TaxAttribute) => void;
}) {
  const { t } = useTranslation('parties');
  const format = useFormat();
  const current = history.filter((a) => validityOn(a, date) === 'current');
  return (
    <Card aria-label={definition.name}>
      <div className="flex items-start justify-between gap-2">
        <div>
          <h2 className="font-semibold">{definition.name}</h2>
          <p className="text-sm text-muted-foreground">
            {current.length > 0
              ? t('tax.inForce', { value: current.map(valueOf).join(', '), date: format.date(date) })
              : t('tax.notInForce', { date: format.date(date) })}
          </p>
        </div>
        {canRegister ? (
          <Button variant="outline" size="sm" aria-label={t('tax.registerNamed', { name: definition.name })} onClick={onRegister}>
            <Plus aria-hidden />
            {t('tax.register')}
          </Button>
        ) : null}
      </div>
      {history.length > 0 ? (
        <ol aria-label={t('tax.timeline', { name: definition.name })} className="mt-4 ml-1.5 border-l border-border">
          {history.map((attribute) => {
            const validity = validityOn(attribute, date);
            const value = valueOf(attribute);
            return (
              <li key={attribute.id} {...(validity === 'current' ? { 'aria-current': 'date' as const } : {})} className="relative pb-5 pl-5 text-sm last:pb-0">
                <span aria-hidden className={cn('absolute top-1 -left-[6.5px] size-3 rounded-full border-2', dots[validity])} />
                <div className="flex flex-wrap items-center gap-2">
                  <span className={cn('font-medium', validity === 'voided' && 'text-muted-foreground line-through')}>{value}</span>
                  <Badge className={validity === 'current' ? 'border-primary text-primary' : undefined}>{t(`tax.validity.${validity}`)}</Badge>
                </div>
                <p className="text-muted-foreground">
                  {attribute.validTo
                    ? t('tax.range', { from: format.date(attribute.validFrom), to: format.date(attribute.validTo) })
                    : t('tax.openRange', { from: format.date(attribute.validFrom) })}
                </p>
                {canManage && !attribute.isVoided ? (
                  <div className="mt-1 flex gap-1">
                    <Button variant="ghost" size="sm" aria-label={t('tax.changeEndNamed', { value })} onClick={() => onEnd(attribute)}>
                      {t('tax.changeEnd')}
                    </Button>
                    <Button variant="ghost" size="sm" aria-label={t('tax.voidNamed', { value })} onClick={() => onVoid(attribute)}>
                      {t('tax.void')}
                    </Button>
                  </div>
                ) : null}
              </li>
            );
          })}
        </ol>
      ) : null}
    </Card>
  );
}

function RegisterForm({ partyId, definition, onDone }: { partyId: string; definition: TaxAttributeDefinition; onDone: () => void }) {
  const { t } = useTranslation('parties');
  const { timeZone } = useFormat();
  const register = useRegisterTaxAttribute(partyId);
  const [form, setForm] = useState({ value: '', validFrom: todayIn(timeZone), validTo: '' });
  const set = (change: Partial<typeof form>) => setForm({ ...form, ...change });
  return (
    <FormShell
      error={register.error}
      disabled={register.isPending || !form.value.trim() || !form.validFrom}
      onSubmit={() =>
        register.mutate(
          { key: definition.key, value: form.value, validFrom: form.validFrom, validTo: form.validTo || null },
          {
            onSuccess: () => {
              toast({ variant: 'success', title: t('saved', { name: definition.name }) });
              onDone();
            },
          },
        )
      }
    >
      {definition.options.length > 0 ? (
        <Field label={t('tax.value')}>
          {(c) => (
            <NativeSelect {...c} required value={form.value} onChange={(e) => set({ value: e.target.value })}>
              <option value="">{t('choose')}</option>
              {definition.options.map((option) => (
                <option key={option.value} value={option.value}>
                  {option.name}
                </option>
              ))}
            </NativeSelect>
          )}
        </Field>
      ) : (
        <TextField label={t('tax.value')} required maxLength={200} value={form.value} onChange={(value) => set({ value })} />
      )}
      <div className="grid gap-4 sm:grid-cols-2">
        <TextField label={t('tax.validFrom')} type="date" required value={form.validFrom} onChange={(validFrom) => set({ validFrom })} />
        <TextField label={t('tax.validTo')} help={t('tax.validToHelp')} type="date" value={form.validTo} onChange={(validTo) => set({ validTo })} />
      </div>
    </FormShell>
  );
}

function EndForm({ partyId, attribute, onDone }: { partyId: string; attribute: TaxAttribute; onDone: () => void }) {
  const { t } = useTranslation('parties');
  const end = useEndTaxAttribute(partyId);
  const [validTo, setValidTo] = useState(attribute.validTo ?? '');
  return (
    <FormShell
      error={end.error}
      disabled={end.isPending}
      onSubmit={() =>
        end.mutate(
          { id: attribute.id, validTo: validTo || null, rowVersion: attribute.rowVersion },
          {
            onSuccess: () => {
              toast({ variant: 'success', title: t('tax.ended') });
              onDone();
            },
          },
        )
      }
    >
      <TextField label={t('tax.validTo')} help={t('tax.validToHelp')} type="date" value={validTo} onChange={setValidTo} />
    </FormShell>
  );
}
