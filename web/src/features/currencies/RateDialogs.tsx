import { useState, type ChangeEvent, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import {
  useCheckImport,
  useImportRates,
  useRateDocuments,
  useRateHistory,
  useRegisterRate,
  useReplaceRate,
  type ExchangeRate,
  type RateType,
} from './api';
import { useCurrencyText } from './useCurrencyText';
import { fieldErrorMessage } from '@/shared/api/queryClient';
import { decimalSeparator } from '@/shared/i18n/format';
import { useFormat } from '@/shared/i18n/useFormat';
import { Button } from '@/shared/ui/button';
import { DialogClose } from '@/shared/ui/dialog';
import { ErrorState } from '@/shared/ui/ErrorState';
import { Field } from '@/shared/ui/field';
import { Input, NativeSelect } from '@/shared/ui/input';
import { Badge, Spinner } from '@/shared/ui/misc';
import { toast } from '@/shared/ui/toast-store';

const hasFieldErrors = (error: { fieldErrors?: Record<string, unknown> } | null) => Object.keys(error?.fieldErrors ?? {}).length > 0;

export function RegisterForm({
  currencies,
  types,
  initial,
  onDone,
}: {
  currencies: string[];
  types: RateType[];
  initial: { from: string; to: string; rateType: string; valueDate: string };
  onDone: () => void;
}) {
  const { t } = useTranslation('currencies');
  const text = useCurrencyText();
  const register = useRegisterRate();
  const [form, setForm] = useState({ ...initial, valueTime: '00:00', rate: '' });
  const set = (name: keyof typeof form) => (event: ChangeEvent<HTMLInputElement | HTMLSelectElement>) =>
    setForm({ ...form, [name]: event.target.value });
  const submit = (event: FormEvent) => {
    event.preventDefault();
    if (register.isPending) return;
    register.mutate(
      {
        ...form,
        valueDate: form.valueDate || null,
        valueTime: form.valueTime ? `${form.valueTime}:00` : null,
        rate: form.rate || null,
      },
      {
        onSuccess: () => {
          toast({ variant: 'success', title: t('rates.saved') });
          onDone();
        },
      },
    );
  };
  return (
    <form noValidate onSubmit={submit} className="space-y-4">
      {register.error && !hasFieldErrors(register.error) ? <ErrorState error={register.error} /> : null}
      <div className="grid gap-4 sm:grid-cols-2">
        {(['from', 'to'] as const).map((side) => (
          <Field key={side} label={t(`rates.${side}`)} error={fieldErrorMessage(register.error, side)}>
            {(c) => (
              <NativeSelect {...c} value={form[side]} onChange={set(side)}>
                {currencies.map((code) => (
                  <option key={code} value={code}>
                    {text.currency(code)}
                  </option>
                ))}
              </NativeSelect>
            )}
          </Field>
        ))}
      </div>
      <Field label={t('rates.type')}>
        {(c) => (
          <NativeSelect {...c} value={form.rateType} onChange={set('rateType')}>
            {types.map(({ code }) => (
              <option key={code} value={code}>
                {text.rateType(code, types)}
              </option>
            ))}
          </NativeSelect>
        )}
      </Field>
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label={t('rates.date')} error={fieldErrorMessage(register.error, 'valueDate')}>
          {(c) => <Input {...c} type="date" required value={form.valueDate} onChange={set('valueDate')} />}
        </Field>
        <Field label={t('rates.time')} help={t('rates.timeHelp')}>
          {(c) => <Input {...c} type="time" value={form.valueTime} onChange={set('valueTime')} />}
        </Field>
      </div>
      <Field
        label={t('rates.rate')}
        help={t('rates.rateHelp', { from: form.from, to: form.to })}
        error={fieldErrorMessage(register.error, 'rate')}
      >
        {(c) => <Input {...c} type="number" min={0} step="any" required autoComplete="off" value={form.rate} onChange={set('rate')} />}
      </Field>
      <Actions label={t('common:actions.save')} disabled={register.isPending} />
    </form>
  );
}

/** Corrige la tasa o la anula; en los dos casos pide el motivo. */
export function ReplaceForm({ rate, mode, onDone }: { rate: ExchangeRate; mode: 'correct' | 'annul'; onDone: () => void }) {
  const { t } = useTranslation('currencies');
  const replace = useReplaceRate(rate.id);
  const [form, setForm] = useState({ rate: '', reason: '' });
  const submit = (event: FormEvent) => {
    event.preventDefault();
    if (replace.isPending || !form.reason.trim() || (mode === 'correct' && !form.rate)) return;
    replace.mutate(
      { rate: mode === 'correct' ? form.rate : null, reason: form.reason },
      {
        onSuccess: () => {
          toast({ variant: 'success', title: t(`${mode}.done`) });
          onDone();
        },
      },
    );
  };
  return (
    <form noValidate onSubmit={submit} className="space-y-4">
      {replace.error && !hasFieldErrors(replace.error) ? <ErrorState error={replace.error} /> : null}
      {mode === 'correct' ? (
        <Field label={t('correct.rate')} error={fieldErrorMessage(replace.error, 'rate')}>
          {(c) => (
            <Input
              {...c}
              type="number"
              min={0}
              step="any"
              required
              autoComplete="off"
              value={form.rate}
              onChange={(e) => setForm({ ...form, rate: e.target.value })}
            />
          )}
        </Field>
      ) : null}
      <Field label={t('rates.reason')} error={fieldErrorMessage(replace.error, 'reason')}>
        {(c) => (
          <Input {...c} required maxLength={500} autoComplete="off" value={form.reason} onChange={(e) => setForm({ ...form, reason: e.target.value })} />
        )}
      </Field>
      <Actions label={t(`${mode}.submit`)} disabled={replace.isPending || !form.reason.trim() || (mode === 'correct' && !form.rate)} />
    </form>
  );
}

/** Cambios de una tasa y documentos que la usaron. */
export function RateHistory({ rate }: { rate: ExchangeRate }) {
  const { t } = useTranslation('currencies');
  const text = useCurrencyText();
  const format = useFormat();
  const history = useRateHistory(rate.id);
  if (history.isError) return <ErrorState error={history.error} onRetry={() => void history.refetch()} />;
  if (!history.data) return <Spinner label={t('common:table.loading')} />;
  return (
    <ol className="space-y-3">
      {history.data.map((item) => (
        <li key={item.id} className="rounded-md border border-border p-3 text-sm">
          <div className="flex items-center justify-between gap-2">
            <span className="font-semibold">{text.rate(item.rate)}</span>
            <Badge>{t(`status.${item.status}`)}</Badge>
          </div>
          <p className="text-muted-foreground">
            {item.source === 'automatic'
              ? t('history.automatic', { provider: text.provider(item.providerCode ?? ''), date: format.dateTime(item.createdAt) })
              : t('history.manual', { name: item.createdBy ?? t('history.unknownUser'), date: format.dateTime(item.createdAt) })}
          </p>
          {item.reason ? <p>{t('history.reason', { reason: item.reason })}</p> : null}
          <Documents rateId={item.id} />
        </li>
      ))}
    </ol>
  );
}

function Documents({ rateId }: { rateId: string }) {
  const { t } = useTranslation('currencies');
  const format = useFormat();
  const documents = useRateDocuments(rateId);
  if (documents.isError) return <ErrorState error={documents.error} onRetry={() => void documents.refetch()} />;
  if (!documents.data) return null;
  if (documents.data.items.length === 0) return <p className="text-muted-foreground">{t('history.noDocuments')}</p>;
  return (
    <>
      <p className="mt-2">{t('history.documents')}</p>
      <ul className="list-disc pl-5">
        {documents.data.items.map((document) => (
          <li key={document.id}>
            {document.number} · {format.date(document.date)}
          </li>
        ))}
      </ul>
    </>
  );
}

/** Comprueba el archivo al elegirlo; solo deja importar si no tiene errores. */
export function ImportForm({ onDone }: { onDone: () => void }) {
  const { t, i18n } = useTranslation('currencies');
  const check = useCheckImport();
  const save = useImportRates();
  const [content, setContent] = useState<string | null>(null);
  const [separator, setSeparator] = useState(() => (decimalSeparator(i18n.language) === ',' ? ',' : '.'));
  const result = check.data;
  const run = (text: string | null, decimal: string) => {
    save.reset();
    if (text) check.mutate({ content: text, decimalSeparator: decimal });
    else check.reset();
  };
  const choose = async (event: ChangeEvent<HTMLInputElement>) => {
    const text = (await event.target.files?.[0]?.text()) ?? null;
    setContent(text);
    run(text, separator);
  };
  const submit = (event: FormEvent) => {
    event.preventDefault();
    if (save.isPending || !content) return;
    save.mutate(
      { content, decimalSeparator: separator },
      {
        onSuccess: (saved) => {
          if (!saved.saved) {
            // Otra persona cambió algo después de comprobarlo.
            run(content, separator);
            return;
          }
          toast({ variant: 'success', title: t('import.done', { count: Number(saved.created) }) });
          onDone();
        },
      },
    );
  };
  const error = save.error ?? check.error;
  const ready = result?.errors.length === 0 && Number(result.created) > 0;
  return (
    <form noValidate onSubmit={submit} className="space-y-4">
      <pre className="overflow-x-auto rounded-md bg-muted p-3 text-xs">{t('import.example')}</pre>
      <Field label={t('import.separator')} help={t('import.separatorHelp')}>
        {(c) => (
          <NativeSelect
            {...c}
            value={separator}
            onChange={(e) => {
              setSeparator(e.target.value);
              run(content, e.target.value);
            }}
          >
            <option value=",">{t('import.comma')}</option>
            <option value=".">{t('import.point')}</option>
          </NativeSelect>
        )}
      </Field>
      <Field label={t('import.file')}>{(c) => <Input {...c} type="file" accept=".csv,text/csv" onChange={(e) => void choose(e)} />}</Field>
      {error ? <ErrorState error={error} /> : null}
      <div role="status" className="text-sm">
        {check.isPending ? <Spinner label={t('import.checking')} /> : null}
        {result ? (
          result.errors.length === 0 ? (
            <p>{t('import.ready', { created: result.created, unchanged: result.unchanged })}</p>
          ) : (
            <>
              <p className="font-medium text-destructive">{t('import.failed', { count: result.errors.length })}</p>
              <ul className="mt-2 max-h-48 space-y-1 overflow-y-auto">
                {result.errors.map((e) => (
                  <li key={`${e.line}-${e.code}`}>
                    {t('import.line', { line: e.line, message: t(`errors:${e.code}`, { ...e.args, defaultValue: e.message }) })}
                  </li>
                ))}
              </ul>
            </>
          )
        ) : null}
      </div>
      <Actions label={t('import.submit')} disabled={!ready || save.isPending || check.isPending} />
    </form>
  );
}

function Actions({ label, disabled }: { label: string; disabled: boolean }) {
  const { t } = useTranslation();
  return (
    <div className="flex justify-end gap-2 pt-2">
      <DialogClose asChild>
        <Button variant="outline">{t('actions.cancel')}</Button>
      </DialogClose>
      <Button type="submit" disabled={disabled}>
        {label}
      </Button>
    </div>
  );
}
