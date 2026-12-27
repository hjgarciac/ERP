import { isPositive, subtractDecimals, sumDecimals, toDecimal } from '@/features/receivables/amounts';
import type { components } from '@/shared/api/schema.gen';

export type SalePayment = components['schemas']['SalePaymentRequest'];

/** Un medio de pago tal como se va escribiendo. */
export interface CollectionLine {
  key: number;
  method: string;
  currency: string;
  /** Lo que entrega el cliente. Vacío, en la moneda de la venta: lo que falte. */
  amount: string;
  reference: string;
}

export const firstLine = (currency: string): CollectionLine => ({ key: 1, method: 'cash', currency, amount: '', reference: '' });

/**
 * - `ready`: se puede cobrar.
 * - `missing`: falta `amount`.
 * - `over`: sobra `amount` y no es efectivo en la moneda de la venta, así que no hay de dónde dar vuelto.
 * - `incomplete`: algo está mal escrito o en blanco, o aún no se sabe cuánto vale.
 */
export type Settlement =
  | { status: 'ready'; payments: SalePayment[]; change: string }
  | { status: 'missing' | 'over'; amount: string }
  | { status: 'incomplete' };

const ZERO = '0';
const isNegative = (value: string) => value.startsWith('-');

/**
 * Reparte lo que entrega el cliente. El vuelto sale solo del efectivo en la moneda de la venta: lo que se registra es lo que se
 * queda en la caja.
 *
 * @param worth lo que vale en la moneda de la venta cada línea en otra moneda, por su clave.
 */
export function settle(
  lines: readonly CollectionLine[],
  total: string | number,
  currency: string,
  worth: ReadonlyMap<number, string>,
): Settlement {
  const blank = lines.filter((l) => l.amount.trim() === '');
  if (blank.length > 1 || blank.some((l) => l.currency !== currency)) return { status: 'incomplete' };
  const values = new Map<number, string>();
  for (const line of lines) {
    if (blank.includes(line)) continue;
    const value = !isPositive(line.amount) ? undefined : line.currency === currency ? toDecimal(line.amount) : worth.get(line.key);
    if (value === undefined) return { status: 'incomplete' };
    values.set(line.key, value);
  }

  const left = subtractDecimals(total, sumDecimals([...values.values()]));
  const [rest] = blank;
  if (rest) {
    if (isNegative(left)) return { status: 'over', amount: left.slice(1) };
    // Nada queda para la línea en blanco: con las demás ya alcanza.
    if (left !== ZERO) values.set(rest.key, left);
  } else if (!isNegative(left) && left !== ZERO) {
    return { status: 'missing', amount: left };
  }

  const change = isNegative(left) ? left.slice(1) : ZERO;
  const isDrawer = (line: CollectionLine) => line.method === 'cash' && line.currency === currency;
  const cash = sumDecimals(lines.filter(isDrawer).map((l) => values.get(l.key) ?? ZERO));
  const kept = subtractDecimals(cash, change);
  // Si el vuelto se lleva todo el efectivo, ese efectivo no hacía falta.
  if (change !== ZERO && (isNegative(kept) || kept === ZERO)) return { status: 'over', amount: change };

  const payments: SalePayment[] = kept === ZERO ? [] : [{ method: 'cash', amount: kept }];
  for (const line of lines) {
    const value = values.get(line.key);
    if (value === undefined || isDrawer(line)) continue;
    payments.push({
      method: line.method,
      amount: line.currency === currency ? value : toDecimal(line.amount),
      ...(line.currency === currency ? {} : { currency: line.currency }),
      ...(line.reference.trim() ? { reference: line.reference.trim() } : {}),
    });
  }
  return { status: 'ready', payments, change };
}
