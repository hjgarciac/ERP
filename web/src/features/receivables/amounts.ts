/** Lo escrito en un campo de dinero, con punto decimal, como lo espera la Api. */
export const toDecimal = (value: string) => value.trim().replace(',', '.');

/** Un número positivo bien escrito. El valor que se envía es el texto: aquí solo se comprueba. */
export const isPositive = (value: string) => /^\d+(\.\d+)?$/.test(toDecimal(value)) && Number(toDecimal(value)) > 0;

/** Como `isPositive`, pero admite cero: lo que se cuenta puede no estar. */
export const isAmount = (value: string) => isPositive(value) || /^0+(\.0+)?$/.test(toDecimal(value));

const SCALE = 4;

/** Suma exacta de importes decimales (4 decimales, numeric(19,4)), sin coma flotante. */
export function sumDecimals(values: readonly (string | number)[]): string {
  const total = values.reduce<bigint>((sum, value) => sum + toUnits(value), 0n);
  return fromUnits(total);
}

export const subtractDecimals = (a: string | number, b: string | number): string => fromUnits(toUnits(a) - toUnits(b));

function toUnits(value: string | number): bigint {
  const text = String(value);
  const negative = text.startsWith('-');
  const [whole = '0', fraction = ''] = text.replace('-', '').split('.');
  const units = BigInt(whole || '0') * 10n ** BigInt(SCALE) + BigInt(fraction.slice(0, SCALE).padEnd(SCALE, '0'));
  return negative ? -units : units;
}

function fromUnits(units: bigint): string {
  const negative = units < 0n;
  const digits = (negative ? -units : units).toString().padStart(SCALE + 1, '0');
  const fraction = digits.slice(-SCALE).replace(/0+$/, '');
  return `${negative ? '-' : ''}${digits.slice(0, -SCALE)}${fraction ? `.${fraction}` : ''}`;
}
