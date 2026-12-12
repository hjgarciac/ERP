import type { CursorPage, DataTableQuery } from '@/shared/ui/data-table/types';

/**
 * DATOS DE DEMOSTRACIÓN. El módulo Catalog aún no expone GET /api/v1/catalog/products; esta fuente en memoria
 * imita su contrato (keyset por orden + id, cursor opaco) para desarrollar la pantalla. Al existir el endpoint,
 * se reemplaza por `unwrap(api.GET('/api/v1/catalog/products', { params: { query }, signal }))`.
 */
export type ProductStatus = 'active' | 'inactive';

export interface Product {
  id: string;
  sku: string;
  name: string;
  category: 'hardware' | 'electrical' | 'plumbing' | 'paint';
  status: ProductStatus;
  /** Decimal exacto como string (numeric(24,8) en BD): nunca float. */
  unitPrice: string;
  currency: string;
  /** Instante UTC (timestamptz). */
  updatedAt: string;
}

const categories: Product['category'][] = ['hardware', 'electrical', 'plumbing', 'paint'];
const currencies = ['USD', 'EUR'];
const nouns = ['Tornillo', 'Cable', 'Tubo', 'Pintura', 'Bisagra', 'Interruptor', 'Codo', 'Brocha', 'Tuerca', 'Llave'];
const adjectives = ['inoxidable', 'galvanizado', 'PVC', 'blanco', 'negro', 'industrial', 'reforzado', 'premium'];

function seededRandom(seed: number): () => number {
  let s = seed;
  return () => {
    s = (s * 1664525 + 1013904223) % 4294967296;
    return s / 4294967296;
  };
}

export const demoProducts: Product[] = (() => {
  const random = seededRandom(42);
  return Array.from({ length: 137 }, (_, i) => {
    const n = i + 1;
    const noun = nouns[Math.floor(random() * nouns.length)]!;
    const adjective = adjectives[Math.floor(random() * adjectives.length)]!;
    const whole = Math.floor(random() * 250_000);
    const fraction = Math.floor(random() * 10_000);
    return {
      id: `0193f3a0-0000-7000-8000-${n.toString().padStart(12, '0')}`,
      sku: `SKU-${n.toString().padStart(5, '0')}`,
      name: `${noun} ${adjective} ${(n % 12) + 1}`,
      category: categories[n % categories.length]!,
      status: random() > 0.15 ? 'active' : 'inactive',
      unitPrice: `${whole}.${fraction.toString().padStart(4, '0')}`,
      currency: currencies[n % currencies.length]!,
      updatedAt: new Date(Date.UTC(2026, 10, 1) + Math.floor(random() * 40 * 86_400_000)).toISOString(),
    } satisfies Product;
  });
})();

type SortKey = 'sku' | 'name' | 'unitPrice' | 'updatedAt';

function compareValues(key: SortKey, a: Product, b: Product): number {
  if (key === 'unitPrice') {
    // Comparación decimal exacta (escala fija de 4): sin pasar por float.
    const x = BigInt(a.unitPrice.replace('.', ''));
    const y = BigInt(b.unitPrice.replace('.', ''));
    return x < y ? -1 : x > y ? 1 : 0;
  }
  return a[key].localeCompare(b[key], 'en');
}

interface Cursor {
  id: string;
}

const encode = (c: Cursor) => btoa(JSON.stringify(c));
const decode = (s: string): Cursor => JSON.parse(atob(s)) as Cursor;

export async function fetchDemoProducts(query: DataTableQuery, signal?: AbortSignal): Promise<CursorPage<Product>> {
  await new Promise((resolve) => setTimeout(resolve, 150)); // latencia simulada
  if (signal?.aborted) throw new DOMException('Aborted', 'AbortError');

  const q = query.filters['q']?.toLowerCase();
  const status = query.filters['status'];
  const category = query.filters['category'];
  const key = (query.sort?.columnId ?? 'sku') as SortKey;
  const direction = query.sort?.direction === 'desc' ? -1 : 1;

  const rows = demoProducts
    .filter((p) => !q || p.sku.toLowerCase().includes(q) || p.name.toLowerCase().includes(q))
    .filter((p) => !status || p.status === status)
    .filter((p) => !category || p.category === category)
    // Keyset: orden total por (columna, id).
    .sort((a, b) => direction * (compareValues(key, a, b) || a.id.localeCompare(b.id)));

  let start = 0;
  if (query.cursor) {
    const { id } = decode(query.cursor);
    const last = rows.findIndex((p) => p.id === id);
    start = last + 1;
  }
  const items = rows.slice(start, start + query.limit);
  const lastItem = items[items.length - 1];
  const nextCursor = lastItem && start + query.limit < rows.length ? encode({ id: lastItem.id }) : null;
  return { items, nextCursor };
}
