import { receivablesKey } from './api';
import { api, unwrap } from '@/shared/api/client';

export interface WorthRequest {
  branchId: string;
  from: string;
  to: string;
  amount: string;
}

export const worthsKey = [...receivablesKey, 'worth'] as const;
export const worthKey = (request: WorthRequest) => [...worthsKey, request] as const;

/** Lo que valdría un pago en otra moneda en un recibo de hoy, con su tasa y su redondeo. */
export const fetchReceiptWorth = ({ branchId, from, to, amount }: WorthRequest, signal: AbortSignal) =>
  unwrap(api.GET('/api/v1/receivables/receipts/conversion', { signal, params: { query: { branchId, from, to, amount } } }));
