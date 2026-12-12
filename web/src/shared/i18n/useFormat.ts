import { useMemo } from 'react';
import { useTranslation } from 'react-i18next';
import { formatDate, formatDateTime, formatMoney, formatNumber, formatQuantity, type DecimalInput } from './format';
import { useRegionalSettings } from './regional';

/** Formateadores ligados al idioma activo y a la zona horaria de la sucursal. */
export function useFormat() {
  const { i18n } = useTranslation();
  const { timeZone } = useRegionalSettings();
  const locale = i18n.language;
  return useMemo(
    () => ({
      locale,
      timeZone,
      number: (value: DecimalInput, options?: Intl.NumberFormatOptions) => formatNumber(locale, value, options),
      money: (amount: DecimalInput, currency: string, options?: Parameters<typeof formatMoney>[3]) =>
        formatMoney(locale, amount, currency, options),
      quantity: (value: DecimalInput, maximumFractionDigits?: number) => formatQuantity(locale, value, maximumFractionDigits),
      date: (isoDate: string, options?: Intl.DateTimeFormatOptions) => formatDate(locale, isoDate, options),
      dateTime: (instant: string | Date, options?: Intl.DateTimeFormatOptions) =>
        formatDateTime(locale, instant, timeZone, options),
    }),
    [locale, timeZone],
  );
}
