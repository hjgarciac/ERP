import { sumDecimals } from './amounts';
import { fetchItem, type OpenItem } from './api';
import { fetchReceiptWorth } from './worth';

/** Con qué se abre el recibo de una factura: la factura, la moneda en que se cobra y cuánto falta en ella. */
export interface CollectStart {
  item: OpenItem;
  currency: string;
  /** Con punto decimal; `null` si no se pudo calcular y hay que escribirlo. */
  amount: string | null;
}

/**
 * Se cobra en la moneda del documento. Un saldo indexado se lleva en la de referencia: se pide lo que vale hoy, con la misma tasa y
 * el mismo redondeo que el recibo. Devuelve `null` si ya no hay nada que cobrar en esa empresa.
 */
export async function fetchCollectStart(itemId: string, companyId: string, branchId: string, signal: AbortSignal): Promise<CollectStart | null> {
  const { item } = await fetchItem('receivable', itemId, signal);
  if (item.nature !== 'charge' || item.cancelled || Number(item.balance) <= 0 || item.companyId !== companyId) return null;
  const balance = sumDecimals([item.balance]);
  const currency = item.indexed ? (item.documentCurrency ?? item.currency) : item.currency;
  if (currency === item.currency) return { item, currency, amount: balance };
  // Sin tasa del día el recibo se abre igual: el cajero escribe el valor o pacta la tasa.
  const worth = await fetchReceiptWorth({ branchId, from: item.currency, to: currency, amount: balance }, signal).catch(() => null);
  return { item, currency, amount: worth && sumDecimals([worth.amount]) };
}
