/**
 * Formato de números, dinero, cantidades y fechas con Intl, según el idioma (BCP 47) y la zona horaria de la sucursal.
 *
 * Reglas (CLAUDE.md, "Modelado de datos"):
 * - Los decimales llegan de la Api como string ("1234.5000") y se formatean SIN pasar por number (Intl acepta
 *   strings decimales con precisión exacta): nunca float para dinero.
 * - Fechas contables/fiscales ("2026-12-31", tipo date) se muestran tal cual, sin conversión de zona horaria.
 * - Instantes (timestamptz en UTC, "2026-12-31T05:00:00Z") se muestran en la zona horaria de la sucursal.
 */
export type DecimalInput = number | bigint | string;

function asIntlNumber(value: DecimalInput): number | bigint | Intl.StringNumericLiteral {
  return value as number | bigint | Intl.StringNumericLiteral;
}

const ISO_DATE = /^(\d{4})-(\d{2})-(\d{2})$/;

export function formatNumber(locale: string, value: DecimalInput, options?: Intl.NumberFormatOptions): string {
  return new Intl.NumberFormat(locale, options).format(asIntlNumber(value));
}

/** Dinero con los decimales de la moneda (ISO 4217), salvo que se indiquen otros (p. ej. precios unitarios). */
export function formatMoney(
  locale: string,
  amount: DecimalInput,
  currency: string,
  options?: Pick<Intl.NumberFormatOptions, 'minimumFractionDigits' | 'maximumFractionDigits' | 'currencyDisplay'>,
): string {
  return new Intl.NumberFormat(locale, { style: 'currency', currency, ...options }).format(asIntlNumber(amount));
}

/** Cantidades: hasta 6 decimales (numeric(19,6)), sin ceros sobrantes. */
export function formatQuantity(locale: string, value: DecimalInput, maximumFractionDigits = 6): string {
  return new Intl.NumberFormat(locale, { maximumFractionDigits }).format(asIntlNumber(value));
}

/** Fecha contable "YYYY-MM-DD": el día no cambia con la zona horaria del navegador. */
export function formatDate(locale: string, isoDate: string, options: Intl.DateTimeFormatOptions = { dateStyle: 'medium' }): string {
  const match = ISO_DATE.exec(isoDate);
  if (!match) throw new RangeError(`Fecha inválida: ${isoDate}`);
  const [, y, m, d] = match;
  const utc = new Date(Date.UTC(Number(y), Number(m) - 1, Number(d)));
  return new Intl.DateTimeFormat(locale, { ...options, timeZone: 'UTC' }).format(utc);
}

/** Instante (ISO 8601 con zona) en la zona horaria indicada (la de la sucursal). */
export function formatDateTime(
  locale: string,
  instant: string | Date,
  timeZone: string,
  options: Intl.DateTimeFormatOptions = { dateStyle: 'medium', timeStyle: 'short' },
): string {
  const date = typeof instant === 'string' ? new Date(instant) : instant;
  if (Number.isNaN(date.getTime())) throw new RangeError(`Instante inválido: ${String(instant)}`);
  return new Intl.DateTimeFormat(locale, { ...options, timeZone }).format(date);
}

/** Separador decimal del idioma ("," en es-CO, "." en en-US). */
export function decimalSeparator(locale: string): string {
  return new Intl.NumberFormat(locale).formatToParts(1.5).find((p) => p.type === 'decimal')?.value ?? '.';
}
