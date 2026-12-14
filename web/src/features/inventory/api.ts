import { api, unwrap } from '@/shared/api/client';
import type { components } from '@/shared/api/schema.gen';
import type { CursorPage, DataTableQuery } from '@/shared/ui/data-table/types';

export type StockRow = components['schemas']['StockBalanceResponse'];

export const permissions = { stockRead: 'inventory.stock.read' } as const;

export const stockKey = ['inventory', 'stock'] as const;

export interface StockFilter {
  productId?: string;
  warehouseId?: string;
}

export const fetchStock = (filter: StockFilter, { cursor, limit }: DataTableQuery, signal: AbortSignal): Promise<CursorPage<StockRow>> =>
  unwrap(
    api.GET('/api/v1/inventory/stock', { signal, params: { query: { ...filter, Limit: limit, ...(cursor ? { Cursor: cursor } : {}) } } }),
  );
