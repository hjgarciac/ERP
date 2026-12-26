import { useQueryClient } from '@tanstack/react-query';
import { useMemo } from 'react';
import { fetchProducts } from '@/features/catalog/api';
import { api, idempotencyHeaders, unwrap } from '@/shared/api/client';
import type { components } from '@/shared/api/schema.gen';
import { useIdempotentMutation } from '@/shared/api/useIdempotentMutation';
import { useOrgContext } from '@/shared/layout/org';
import type { CursorPage, DataTableQuery } from '@/shared/ui/data-table/types';

type Schemas = components['schemas'];

export type StockRow = Schemas['StockBalanceResponse'];
export type Kardex = Schemas['KardexResponse'];
export type KardexLine = Schemas['KardexLineResponse'];
export type ProductCost = Schemas['ProductCostResponse'];
export type InventoryAlert = Schemas['InventoryAlertResponse'];
export type Adjustment = Schemas['AdjustmentResponse'];
export type Count = Schemas['CountResponse'];
export type CountLine = Schemas['CountLineResponse'];
export type CountCapture = Schemas['CountCaptureResponse'];
export type Transfer = Schemas['TransferResponse'];
export type TransferLine = Schemas['TransferLineResponse'];
export type StockLevel = Schemas['StockLevelResponse'];
export type StockLevelInput = Schemas['SaveStockLevelRequest'];
export type Period = Schemas['PeriodResponse'];

export const permissions = {
  stockRead: 'inventory.stock.read',
  kardexRead: 'inventory.kardex.read',
  adjustmentCreate: 'inventory.adjustment.create',
  adjustmentApprove: 'inventory.adjustment.approve',
  countManage: 'inventory.count.manage',
  countCapture: 'inventory.count.capture',
  transferDispatch: 'inventory.transfer.dispatch',
  transferReceive: 'inventory.transfer.receive',
  periodClose: 'inventory.period.close',
  periodReopen: 'inventory.period.reopen',
  stockLevelManage: 'inventory.stock_level.manage',
} as const;

/** Motivos de ajuste que una persona elige; <c>transfer_difference</c> solo lo crea el cierre de una transferencia. */
export const adjustmentReasons = ['damage', 'loss', 'expiry', 'correction', 'physical_count', 'other'] as const;

export const inventoryKey = ['inventory'] as const;
export const stockKey = [...inventoryKey, 'stock'] as const;
export const kardexKey = [...inventoryKey, 'kardex'] as const;
export const adjustmentsKey = [...inventoryKey, 'adjustments'] as const;
export const countsKey = [...inventoryKey, 'counts'] as const;
export const transfersKey = [...inventoryKey, 'transfers'] as const;
export const periodsKey = [...inventoryKey, 'periods'] as const;
export const stockLevelsKey = [...inventoryKey, 'stock-levels'] as const;
export const alertsKey = [...inventoryKey, 'alerts'] as const;

const base = '/api/v1/inventory';
const page = ({ cursor, limit }: DataTableQuery) => ({ Limit: limit, ...(cursor ? { Cursor: cursor } : {}) });

export interface StockFilter {
  productId?: string;
  warehouseId?: string;
}

export const fetchStock = (filter: StockFilter, query: DataTableQuery, signal: AbortSignal): Promise<CursorPage<StockRow>> =>
  unwrap(api.GET(`${base}/stock`, { signal, params: { query: { ...filter, ...page(query) } } }));

/** Productos que se almacenan, para elegir en los filtros y en los documentos. */
export async function fetchStockable(query: DataTableQuery, signal: AbortSignal) {
  const found = await fetchProducts({ ...query, filters: { ...query.filters, type: 'stockable' } }, signal);
  return {
    ...found,
    items: found.items.map((p) => ({
      id: p.id,
      label: `${p.sku} · ${p.name}`,
      unit: p.baseUnit,
      tracksLots: p.tracksLots,
      tracksExpiry: p.tracksExpiry,
    })),
  };
}

/** Almacenes al alcance del usuario, estables entre renders. */
export function useWarehouses() {
  const warehouses = useOrgContext().data?.warehouses;
  return useMemo(() => warehouses ?? [], [warehouses]);
}

// ---------- Mínimos y máximos ----------

export const fetchStockLevels = (warehouseId: string, query: DataTableQuery, signal: AbortSignal): Promise<CursorPage<StockLevel>> =>
  unwrap(api.GET(`${base}/stock-levels`, { signal, params: { query: { ...(warehouseId ? { warehouseId } : {}), ...page(query) } } }));

export function useSaveStockLevel() {
  const client = useQueryClient();
  return useIdempotentMutation({
    meta: { suppressErrorToast: true },
    mutationFn: (body: StockLevelInput, key: string) => unwrap(api.PUT(`${base}/stock-levels`, { headers: idempotencyHeaders(key), body })),
    onSuccess: () => client.invalidateQueries({ queryKey: stockLevelsKey }),
  });
}

export function useDeleteStockLevel() {
  const client = useQueryClient();
  return useIdempotentMutation({
    mutationFn: ({ id }: { id: string }, key: string) =>
      unwrap(api.DELETE(`${base}/stock-levels/{stockLevelId}`, { params: { path: { stockLevelId: id } }, headers: idempotencyHeaders(key) })),
    onSuccess: () => client.invalidateQueries({ queryKey: stockLevelsKey }),
  });
}

// ---------- Kardex, costos y alertas ----------

export interface KardexFilter {
  productId: string;
  warehouseId: string;
  from: string;
  to: string;
}

export const fetchKardex = (filter: KardexFilter, cursor: string | null, signal: AbortSignal): Promise<Kardex> =>
  unwrap(api.GET(`${base}/kardex`, { signal, params: { query: { ...filter, Limit: 200, ...(cursor ? { Cursor: cursor } : {}) } } }));

export const fetchCosts = (productId: string, signal: AbortSignal): Promise<ProductCost[]> =>
  unwrap(api.GET(`${base}/costs`, { signal, params: { query: { productId } } }));

export const fetchAlerts = (includeAcknowledged: boolean, query: DataTableQuery, signal: AbortSignal): Promise<CursorPage<InventoryAlert>> =>
  unwrap(api.GET(`${base}/alerts`, { signal, params: { query: { includeAcknowledged, ...page(query) } } }));

export function useAcknowledgeAlert() {
  const client = useQueryClient();
  return useIdempotentMutation({
    mutationFn: ({ id }: { id: string }, key: string) =>
      unwrap(api.POST(`${base}/alerts/{alertId}/acknowledge`, { params: { path: { alertId: id } }, headers: idempotencyHeaders(key) })),
    onSuccess: () => client.invalidateQueries({ queryKey: alertsKey }),
  });
}

// ---------- Ajustes ----------

export const fetchAdjustments = (
  branchId: string,
  status: string,
  query: DataTableQuery,
  signal: AbortSignal,
): Promise<CursorPage<Adjustment>> =>
  unwrap(
    api.GET(`${base}/adjustments`, {
      signal,
      params: { query: { branchId, ...(status ? { status } : {}), ...page(query) } },
    }),
  );

/** A diferencia de la lista, trae el nombre de los productos y las ubicaciones. */
export const fetchAdjustment = (id: string, signal: AbortSignal): Promise<Adjustment> =>
  unwrap(api.GET(`${base}/adjustments/{adjustmentId}`, { signal, params: { path: { adjustmentId: id } } }));

export function useCreateAdjustment() {
  const client = useQueryClient();
  return useIdempotentMutation({
    mutationFn: (body: Schemas['CreateAdjustmentRequest'], key: string) =>
      unwrap(api.POST(`${base}/adjustments`, { body, headers: idempotencyHeaders(key) })),
    onSuccess: () => client.invalidateQueries({ queryKey: inventoryKey }),
  });
}

export function useReviewAdjustment() {
  const client = useQueryClient();
  return useIdempotentMutation({
    mutationFn: ({ id, action, reason, rowVersion }: { id: string; action: 'approve' | 'reject'; reason?: string; rowVersion: number | string }, key: string) =>
      unwrap(
        action === 'approve'
          ? api.POST(`${base}/adjustments/{adjustmentId}/approve`, {
              params: { path: { adjustmentId: id } }, body: { reason: null, rowVersion }, headers: idempotencyHeaders(key),
            })
          : api.POST(`${base}/adjustments/{adjustmentId}/reject`, {
              params: { path: { adjustmentId: id } }, body: { reason: reason ?? null, rowVersion }, headers: idempotencyHeaders(key),
            }),
      ),
    onSuccess: () => client.invalidateQueries({ queryKey: inventoryKey }),
  });
}

// ---------- Conteos ----------

export const fetchCounts = (status: string, query: DataTableQuery, signal: AbortSignal): Promise<CursorPage<Count>> =>
  unwrap(api.GET(`${base}/counts`, { signal, params: { query: { ...(status ? { status } : {}), ...page(query) } } }));

export const fetchCount = (id: string, signal: AbortSignal): Promise<Count> =>
  unwrap(api.GET(`${base}/counts/{countId}`, { signal, params: { path: { countId: id } } }));

export function useCreateCount() {
  const client = useQueryClient();
  return useIdempotentMutation({
    mutationFn: (body: Schemas['CreateCountRequest'], key: string) =>
      unwrap(api.POST(`${base}/counts`, { body, headers: idempotencyHeaders(key) })),
    onSuccess: () => client.invalidateQueries({ queryKey: countsKey }),
  });
}

export function useCaptureCount(countId: string) {
  const client = useQueryClient();
  return useIdempotentMutation({
    mutationFn: (body: Schemas['CaptureCountRequest'], key: string) =>
      unwrap(api.POST(`${base}/counts/{countId}/captures`, { params: { path: { countId } }, body, headers: idempotencyHeaders(key) })),
    onSuccess: () => client.invalidateQueries({ queryKey: [...countsKey, countId] }),
  });
}

export type CountAction = 'reconcile' | 'reopen' | 'cancel' | 'adjust';

export function useCountAction(countId: string) {
  const client = useQueryClient();
  return useIdempotentMutation({
    mutationFn: ({ action, uncountedAsZero }: { action: CountAction; uncountedAsZero?: boolean }, key: string) => {
      const options = { params: { path: { countId } }, headers: idempotencyHeaders(key) };
      switch (action) {
        case 'reconcile':
          return unwrap(api.POST(`${base}/counts/{countId}/reconcile`, { ...options, body: { uncountedAsZero: uncountedAsZero ?? false } }));
        case 'reopen':
          return unwrap(api.POST(`${base}/counts/{countId}/reopen`, options));
        case 'cancel':
          return unwrap(api.POST(`${base}/counts/{countId}/cancel`, options));
        default:
          return unwrap(api.POST(`${base}/counts/{countId}/adjust`, options));
      }
    },
    onSuccess: () => client.invalidateQueries({ queryKey: inventoryKey }),
  });
}

// ---------- Transferencias ----------

export const fetchTransfers = (status: string, query: DataTableQuery, signal: AbortSignal): Promise<CursorPage<Transfer>> =>
  unwrap(api.GET(`${base}/transfers`, { signal, params: { query: { ...(status ? { status } : {}), ...page(query) } } }));

export function useDispatchTransfer() {
  const client = useQueryClient();
  return useIdempotentMutation({
    mutationFn: (body: Schemas['DispatchTransferRequest'], key: string) =>
      unwrap(api.POST(`${base}/transfers`, { body, headers: idempotencyHeaders(key) })),
    onSuccess: () => client.invalidateQueries({ queryKey: inventoryKey }),
  });
}

export function useReceiveTransfer() {
  const client = useQueryClient();
  return useIdempotentMutation({
    mutationFn: ({ id, ...body }: Schemas['ReceiveTransferRequest'] & { id: string }, key: string) =>
      unwrap(api.POST(`${base}/transfers/{transferId}/receipts`, { params: { path: { transferId: id } }, body, headers: idempotencyHeaders(key) })),
    onSuccess: () => client.invalidateQueries({ queryKey: inventoryKey }),
  });
}

export function useCloseTransfer() {
  const client = useQueryClient();
  return useIdempotentMutation({
    mutationFn: ({ id, ...body }: Schemas['CloseTransferRequest'] & { id: string }, key: string) =>
      unwrap(api.POST(`${base}/transfers/{transferId}/close`, { params: { path: { transferId: id } }, body, headers: idempotencyHeaders(key) })),
    onSuccess: () => client.invalidateQueries({ queryKey: inventoryKey }),
  });
}

// ---------- Periodos ----------

export const fetchPeriods = (companyId: string, signal: AbortSignal): Promise<Period[]> =>
  unwrap(api.GET(`${base}/periods`, { signal, params: { query: { companyId } } }));

export function useClosePeriod() {
  const client = useQueryClient();
  return useIdempotentMutation({
    mutationFn: (body: Schemas['ClosePeriodRequest'], key: string) =>
      unwrap(api.POST(`${base}/periods/close`, { body, headers: idempotencyHeaders(key) })),
    onSuccess: () => client.invalidateQueries({ queryKey: periodsKey }),
  });
}

export function useReopenPeriod() {
  const client = useQueryClient();
  return useIdempotentMutation({
    mutationFn: (body: Schemas['ReopenPeriodRequest'], key: string) =>
      unwrap(api.POST(`${base}/periods/reopen`, { body, headers: idempotencyHeaders(key) })),
    onSuccess: () => client.invalidateQueries({ queryKey: periodsKey }),
  });
}
