import { isPositive, toDecimal } from './amounts';
import type { ApplicationInput, OpenItem } from './api';

/** Lo elegido por factura: cuánto se le abona (en su moneda). Vacío = todo lo que alcance. */
export type Chosen = Record<string, string>;

/** En el orden en que vencen, que es el orden en que se muestran y se aplican. */
export const toApplications = (items: readonly OpenItem[], chosen: Chosen): ApplicationInput[] =>
  items
    .filter((i) => chosen[i.id] !== undefined)
    .map((i) => ({ itemId: i.id, amount: chosen[i.id]!.trim() === '' ? null : toDecimal(chosen[i.id]!), creditAmount: null }));

export const isValidChoice = (items: readonly OpenItem[], chosen: Chosen): boolean =>
  items.every((i) => {
    const amount = chosen[i.id];
    return amount === undefined || amount.trim() === '' || (isPositive(amount) && Number(toDecimal(amount)) <= Number(i.balance));
  });

/** «categoría = cuenta», una por línea; las que no se entienden se devuelven aparte. */
export function parseAccounts(text: string): { accounts: Record<string, string>; invalid: string[] } {
  const accounts: Record<string, string> = {};
  const invalid: string[] = [];
  for (const line of text.split('\n').map((l) => l.trim()).filter(Boolean)) {
    const match = /^([^=\s]+)\s*=\s*(\S.*)$/.exec(line);
    if (match) accounts[match[1]!] = match[2]!;
    else invalid.push(line);
  }
  return { accounts, invalid };
}

/** Primer y último día del mes anterior a una fecha AAAA-MM-DD: lo que normalmente se está cerrando. */
export function previousMonth(today: string): { from: string; to: string } {
  const [year = 0, month = 1] = today.split('-').map(Number);
  const iso = (date: Date) => date.toISOString().slice(0, 10);
  return { from: iso(new Date(Date.UTC(year, month - 2, 1))), to: iso(new Date(Date.UTC(year, month - 1, 0))) };
}
