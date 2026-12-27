import { Plus, Trash2 } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { isAmount, isPositive, toDecimal } from './amounts';
import type { CashLine } from './cash';
import { useFormat } from '@/shared/i18n/useFormat';
import { Button } from '@/shared/ui/button';
import { Field } from '@/shared/ui/field';
import { Input, NativeSelect } from '@/shared/ui/input';

/** Un importe y, debajo, cómo se entendió: «115.000» son ciento quince, y en un arqueo eso no se puede deshacer. */
export function CashAmountField({
  label,
  currency,
  value,
  allowZero = false,
  onChange,
}: {
  label: string;
  currency: string;
  value: string;
  allowZero?: boolean;
  onChange: (value: string) => void;
}) {
  const { t } = useTranslation('receivables');
  const format = useFormat();
  const valid = (allowZero ? isAmount : isPositive)(value);
  return (
    <Field
      label={label}
      help={valid ? t('cash.readAs', { amount: format.money(toDecimal(value), currency) }) : undefined}
      error={value.trim() !== '' && !valid ? t(allowZero ? 'cash.countInvalid' : 'entry.amountInvalid') : undefined}
    >
      {(c) => <Input {...c} inputMode="decimal" autoComplete="off" value={value} onChange={(e) => onChange(e.target.value)} />}
    </Field>
  );
}

/** Efectivo por moneda, cada una una sola vez. */
export function CashAmounts({
  lines,
  currencies,
  allowZero = false,
  onChange,
}: {
  lines: CashLine[];
  currencies: readonly string[];
  /** Al contar: una moneda que se movió puede haber quedado en cero. */
  allowZero?: boolean;
  onChange: (lines: CashLine[]) => void;
}) {
  const { t } = useTranslation('receivables');
  const free = currencies.filter((c) => !lines.some((l) => l.currency === c));
  const change = (key: number, patch: Partial<CashLine>) => onChange(lines.map((l) => (l.key === key ? { ...l, ...patch } : l)));
  return (
    <div className="space-y-3">
      {lines.map((l, index) => (
        <fieldset key={l.key} className="grid grid-cols-[7rem_1fr_auto] items-start gap-3">
          <legend className="sr-only">{t('cash.line', { line: index + 1 })}</legend>
          <Field label={t('items.currency')}>
            {(c) => (
              <NativeSelect {...c} value={l.currency} onChange={(e) => change(l.key, { currency: e.target.value })}>
                {currencies
                  .filter((code) => code === l.currency || free.includes(code))
                  .map((code) => (
                    <option key={code}>{code}</option>
                  ))}
              </NativeSelect>
            )}
          </Field>
          <CashAmountField label={t('entry.amount')} currency={l.currency} value={l.amount} allowZero={allowZero} onChange={(amount) => change(l.key, { amount })} />
          {lines.length > 1 ? (
            <Button
              variant="ghost"
              size="icon"
              className="mt-6"
              aria-label={t('cash.removeLine', { currency: l.currency })}
              onClick={() => onChange(lines.filter((x) => x.key !== l.key))}
            >
              <Trash2 aria-hidden />
            </Button>
          ) : null}
        </fieldset>
      ))}
      {free.length > 0 ? (
        <Button
          variant="outline"
          size="sm"
          onClick={() => onChange([...lines, { key: Math.max(-1, ...lines.map((l) => l.key)) + 1, currency: free[0]!, amount: '' }])}
        >
          <Plus aria-hidden />
          {t('cash.addCurrency')}
        </Button>
      ) : null}
    </div>
  );
}
