import { useQuery } from '@tanstack/react-query';
import { Link } from '@tanstack/react-router';
import { Plus, Trash2 } from 'lucide-react';
import { useMemo, type RefObject } from 'react';
import { useTranslation } from 'react-i18next';
import type { CollectionLine, Settlement } from './collection';
import type { Worth } from './useSettlement';
import { permissions as currencyPermissions, useRateTypes } from '@/features/currencies/api';
import { RATE_DECIMALS } from '@/features/currencies/useCurrencyText';
import { isPositive, toDecimal } from '@/features/receivables/amounts';
import { paymentMethods, permissions as cashPermissions } from '@/features/receivables/api';
import { currentSessionKey, fetchCurrentSession } from '@/features/receivables/cash';
import { usePermissions } from '@/shared/auth/me';
import { useFormat } from '@/shared/i18n/useFormat';
import { Button } from '@/shared/ui/button';
import { ErrorState } from '@/shared/ui/ErrorState';
import { Field } from '@/shared/ui/field';
import { Input, NativeSelect } from '@/shared/ui/input';

/** Con qué paga el cliente y cuánto vuelto se le da. */
export function CollectionPanel({
  lines,
  onChange,
  currency,
  branchId,
  settlement,
  worth,
  error,
  amountRef,
}: {
  lines: CollectionLine[];
  onChange: (lines: CollectionLine[]) => void;
  /** La de la venta. */
  currency: string;
  branchId: string;
  settlement: Settlement;
  worth: ReadonlyMap<number, Worth>;
  error: unknown;
  /** Lo que se recibe en la primera línea, para llegar con el teclado. */
  amountRef: RefObject<HTMLInputElement | null>;
}) {
  const { t } = useTranslation('sales');
  const format = useFormat();
  const rateTypes = useRateTypes(usePermissions()(currencyPermissions.ratesRead));
  const currencies = useMemo(() => [...new Set([currency, ...(rateTypes.data?.currencies ?? [])])], [currency, rateTypes.data]);
  const change = (key: number, patch: Partial<CollectionLine>) => onChange(lines.map((l) => (l.key === key ? { ...l, ...patch } : l)));

  const help = (line: CollectionLine) => {
    if (line.amount.trim() === '') return line.currency === currency ? t('collect.blank') : undefined;
    if (!isPositive(line.amount)) return undefined;
    const read = format.money(toDecimal(line.amount), line.currency);
    const value = worth.get(line.key);
    // «115.000» son ciento quince: se muestra cómo se entendió.
    if (line.currency === currency) return t('collect.readAs', { amount: read });
    return value
      ? t('collect.worth', { amount: read, worth: format.money(value.amount, currency), rate: format.quantity(value.rate, RATE_DECIMALS) })
      : error
        ? t('collect.readAs', { amount: read })
        : t('collect.calculating', { amount: read });
  };

  return (
    <div className="space-y-3">
      {lines.map((line, index) => (
        <fieldset key={line.key} className="space-y-2">
          <legend className="sr-only">{t('collect.line', { line: index + 1 })}</legend>
          <div className="flex items-end gap-2 [&>div]:min-w-0 [&>div]:flex-1">
            <Field label={t('collect.method')}>
              {(c) => (
                <NativeSelect {...c} value={line.method} onChange={(e) => change(line.key, { method: e.target.value })}>
                  {paymentMethods.map((m) => (
                    <option key={m} value={m}>
                      {t(`receivables:methods.${m}`)}
                    </option>
                  ))}
                </NativeSelect>
              )}
            </Field>
            {currencies.length > 1 ? (
              <Field label={t('collect.currency')}>
                {(c) => (
                  <NativeSelect {...c} value={line.currency} onChange={(e) => change(line.key, { currency: e.target.value })}>
                    {currencies.map((code) => (
                      <option key={code}>{code}</option>
                    ))}
                  </NativeSelect>
                )}
              </Field>
            ) : null}
            {lines.length > 1 ? (
              <Button
                variant="ghost"
                size="icon"
                aria-label={t('collect.removeLine', { line: index + 1 })}
                onClick={() => onChange(lines.filter((l) => l.key !== line.key))}
              >
                <Trash2 aria-hidden />
              </Button>
            ) : null}
          </div>
          <Field
            label={t(line.method === 'cash' ? 'collect.received' : 'collect.amount')}
            help={help(line)}
            error={line.amount.trim() !== '' && !isPositive(line.amount) ? t('collect.amountInvalid') : undefined}
          >
            {(c) => (
              <Input
                {...c}
                ref={index === 0 ? amountRef : undefined}
                inputMode="decimal"
                autoComplete="off"
                value={line.amount}
                onChange={(e) => change(line.key, { amount: e.target.value })}
              />
            )}
          </Field>
          {line.method === 'cash' ? null : (
            <Field label={t('collect.reference')}>
              {(c) => (
                <Input {...c} maxLength={100} autoComplete="off" value={line.reference} onChange={(e) => change(line.key, { reference: e.target.value })} />
              )}
            </Field>
          )}
        </fieldset>
      ))}
      {error ? <ErrorState error={error} /> : null}
      <SettlementStatus settlement={settlement} currency={currency} />
      <Button
        variant="outline"
        size="sm"
        onClick={() => onChange([...lines, { key: Math.max(...lines.map((l) => l.key)) + 1, method: 'card', currency, amount: '', reference: '' }])}
      >
        <Plus aria-hidden />
        {t('collect.addLine')}
      </Button>
      {lines.some((l) => l.method === 'cash') ? <CashSessionNotice branchId={branchId} /> : null}
    </div>
  );
}

function SettlementStatus({ settlement, currency }: { settlement: Settlement; currency: string }) {
  const { t } = useTranslation('sales');
  const format = useFormat();
  return (
    <div role="status">
      {settlement.status === 'ready' && settlement.change !== '0' ? (
        <p className="flex justify-between gap-2 text-lg font-semibold">
          <span>{t('collect.change')}</span>
          <span className="tabular-nums">{format.money(settlement.change, currency)}</span>
        </p>
      ) : null}
      {settlement.status === 'missing' || settlement.status === 'over' ? (
        <p className="text-sm text-amber-700 dark:text-amber-400">
          {t(`collect.${settlement.status}`, { amount: format.money(settlement.amount, currency), currency })}
        </p>
      ) : null}
    </div>
  );
}

/** Sin turno abierto el efectivo no entra en ningún arqueo; quien no maneja caja no tiene nada que hacer al respecto. */
function CashSessionNotice({ branchId }: { branchId: string }) {
  const { t } = useTranslation('sales');
  const operates = usePermissions()(cashPermissions.cashSessionOperate);
  const current = useQuery({
    queryKey: currentSessionKey,
    queryFn: ({ signal }) => fetchCurrentSession(signal),
    enabled: operates,
    meta: { suppressErrorToast: true },
  });
  if (!operates || !current.isSuccess || current.data?.session.branchId === branchId) return null;
  return (
    <p className="text-sm text-amber-700 dark:text-amber-400">
      {t(current.data ? 'collect.sessionElsewhere' : 'collect.noSession')}{' '}
      <Link to="/receivables/cash" className="underline">
        {t('collect.goToCash')}
      </Link>
    </p>
  );
}
