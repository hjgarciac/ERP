import { useQueryClient } from '@tanstack/react-query';
import { api, idempotencyHeaders, unwrap } from '@/shared/api/client';
import type { components } from '@/shared/api/schema.gen';
import { useIdempotentMutation } from '@/shared/api/useIdempotentMutation';
import type { CursorPage, DataTableQuery } from '@/shared/ui/data-table/types';

type Schemas = components['schemas'];

export type PurchaseSummary = Schemas['PurchaseDocumentSummary'];
export type PurchaseDocument = Schemas['PurchaseDocumentResponse'];
export type ReceivableLine = Schemas['SourcePendingResponse'];
export type ScannedLine = Schemas['ReceiptScanResponse'];
export type ReceiptLine = Schemas['PurchaseReceiptLineRequest'];

export const permissions = {
  orderRead: 'purchasing.order.read',
  receiptCreate: 'purchasing.receipt.create',
} as const;

export const purchasingKey = ['purchasing'] as const;
export const pendingReceiptsKey = (branchId: string | undefined) => [...purchasingKey, 'pending-receipts', branchId ?? ''] as const;
export const receivableKey = (orderId: string) => [...purchasingKey, 'receivable', orderId] as const;

const base = '/api/v1/purchasing';

/** Órdenes emitidas de la sucursal con algo por recibir, con su avance. */
export const fetchPendingReceipts = (
  branchId: string | undefined,
  { cursor, limit }: Pick<DataTableQuery, 'cursor' | 'limit'>,
  signal: AbortSignal,
): Promise<CursorPage<PurchaseSummary>> =>
  unwrap(
    api.GET(`${base}/orders/pending-receipts`, {
      signal,
      params: { query: { Limit: limit, ...(cursor ? { Cursor: cursor } : {}), ...(branchId ? { branchId } : {}) } },
    }),
  );

/** Lo pendiente de cada línea de la orden, en la unidad de la línea. */
export const fetchReceivable = (orderId: string, signal: AbortSignal): Promise<ReceivableLine[]> =>
  unwrap(api.GET(`${base}/orders/{id}/receivable`, { signal, params: { path: { id: orderId } } }));

/** La línea de la orden que corresponde a un código escaneado (código de barras, del producto o de su empaque). */
export const scanOrderLine = (orderId: string, code: string, signal?: AbortSignal): Promise<ScannedLine> =>
  unwrap(api.GET(`${base}/orders/{id}/scan`, { ...(signal ? { signal } : {}), params: { path: { id: orderId }, query: { code } } }));

export interface ReceiveVariables {
  orderId: string;
  lines: ReceiptLine[];
}

/** Crea y emite la recepción: da entrada al inventario y recalcula el costo promedio. */
export function useReceiveOrder() {
  const queryClient = useQueryClient();
  return useIdempotentMutation({
    meta: { suppressErrorToast: true },
    mutationFn: ({ orderId, lines }: ReceiveVariables, key: string): Promise<PurchaseDocument> =>
      unwrap(api.POST(`${base}/receipts/from-order`, { headers: idempotencyHeaders(key), body: { orderId, lines, issue: true } })),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: purchasingKey }),
  });
}
