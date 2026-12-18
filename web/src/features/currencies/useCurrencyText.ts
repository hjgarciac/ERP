import { useMemo } from 'react';
import { useTranslation } from 'react-i18next';
import { useFormat } from '@/shared/i18n/useFormat';
import type { RateType } from './api';

/** Decimales con que se muestran las tasas de cambio (numeric(24,10) en la base). */
export const RATE_DECIMALS = 10;

/** Nombres de monedas (los pone el navegador), tipos, fuentes y tasas en el idioma del usuario. */
export function useCurrencyText() {
  const { t } = useTranslation('currencies');
  const format = useFormat();
  return useMemo(() => {
    const names = new Intl.DisplayNames([format.locale], { type: 'currency' });
    return {
      currency: (code: string) => {
        const name = names.of(code);
        return name && name !== code ? `${code} · ${name}` : code;
      },
      currencyName: (code: string) => names.of(code) ?? code,
      rateType: (code: string, types: readonly RateType[] = []) =>
        types.find((type) => type.code === code)?.name ?? t(`types.standard.${code}`, { defaultValue: code }),
      provider: (code: string) => t(`providers.${code}`, { defaultValue: code }),
      rate: (value: string | number) => format.quantity(value, RATE_DECIMALS),
      /** Fecha valor, con la hora solo si no rige desde el comienzo del día. */
      moment: (date: string, time: string) => (time.startsWith('00:00') ? format.date(date) : `${format.date(date)}, ${time.slice(0, 5)}`),
    };
  }, [t, format]);
}
