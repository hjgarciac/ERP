import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useCallback } from 'react';
import { useTranslation } from 'react-i18next';
import { api, idempotencyHeaders, unwrap } from '@/shared/api/client';
import type { components } from '@/shared/api/schema.gen';
import { useIdempotentMutation } from '@/shared/api/useIdempotentMutation';
import { catalogProductsRead } from '@/shared/auth/access';
import { usePermissions } from '@/shared/auth/me';
import type { CursorPage, DataTableQuery } from '@/shared/ui/data-table/types';

type Schemas = components['schemas'];
export type Unit = Schemas['UnitResponse'];
export type Category = Schemas['CategoryResponse'];
export type ProductListItem = Schemas['ProductListItemResponse'];
export type Product = Schemas['ProductResponse'];
export type ProductDetail = Schemas['ProductDetailResponse'];
export type ProductUnit = Schemas['ProductUnitResponse'];
export type Barcode = Schemas['BarcodeResponse'];
export type KitComponent = Schemas['KitComponentResponse'];
export type PriceList = Schemas['CatalogPriceListResponse'];
export type PriceRow = Schemas['PriceRowResponse'];
export type ResolvedPrice = Schemas['ResolvedPriceResponse'];

export const permissions = {
  productsRead: catalogProductsRead,
  productsWrite: 'catalog.products.write',
  pricesRead: 'catalog.prices.read',
  pricesWrite: 'catalog.prices.write',
} as const;

export const productTypes = ['stockable', 'service', 'kit'] as const;

const catalogKey = ['catalog'] as const;
export const productsKey = [...catalogKey, 'products', 'list'] as const;
export const pricesKey = [...catalogKey, 'prices', 'list'] as const;

/** Las estándar llegan traducidas: se guardan por idioma. */
export function useUnits(enabled = true) {
  const { i18n } = useTranslation();
  return useQuery({
    queryKey: [...catalogKey, 'uoms', i18n.language],
    enabled,
    queryFn: ({ signal }) => unwrap(api.GET('/api/v1/catalog/uoms', { signal })),
  });
}

/** Nombre de una unidad por su código; el propio código mientras carga o sin permiso para consultar el catálogo. */
export function useUnitName() {
  const units = useUnits(usePermissions()(catalogProductsRead)).data?.items;
  return useCallback((code: string) => units?.find((u) => u.code === code)?.name ?? code, [units]);
}

export function useCategories() {
  return useQuery({
    queryKey: [...catalogKey, 'categories'],
    queryFn: async ({ signal }) => (await unwrap(api.GET('/api/v1/catalog/categories', { signal }))).items,
  });
}

function useTaxCategoryLists<T>(select: (lists: Schemas['TaxCategoriesResponse']) => T) {
  const { i18n } = useTranslation();
  return useQuery({
    queryKey: [...catalogKey, 'tax-categories', i18n.language],
    queryFn: ({ signal }) => unwrap(api.GET('/api/v1/catalog/tax-categories', { signal })),
    select,
  });
}

export const useTaxCategories = () => useTaxCategoryLists((lists) => lists.items);

/** Conceptos por los que se retiene al comprar o vender el producto. */
export const useWithholdingCategories = () => useTaxCategoryLists((lists) => lists.withholdingItems);

const defined = (values: Record<string, string | undefined>): Record<string, string> =>
  Object.fromEntries(Object.entries(values).filter((e): e is [string, string] => Boolean(e[1])));

/** Los mismos filtros de la tabla, para la exportación completa en el servidor. */
export const productExport = {
  list: 'catalog.products',
  parameters: (filters: Record<string, string>) =>
    defined({
      search: filters['q'],
      type: filters['type'],
      categoryId: filters['category'],
      isActive: filters['status'] ? String(filters['status'] === 'active') : undefined,
    }),
};

export const fetchProducts = ({ cursor, limit, filters }: DataTableQuery, signal: AbortSignal): Promise<CursorPage<ProductListItem>> =>
  unwrap(
    api.GET('/api/v1/catalog/products', {
      signal,
      params: {
        query: {
          Limit: limit,
          ...(cursor ? { Cursor: cursor } : {}),
          ...(filters['q'] ? { search: filters['q'] } : {}),
          ...(filters['type'] ? { type: filters['type'] } : {}),
          ...(filters['category'] ? { categoryId: filters['category'] } : {}),
          ...(filters['status'] ? { isActive: filters['status'] === 'active' } : {}),
        },
      },
    }),
  );

export function useProduct(productId: string | null) {
  return useQuery({
    queryKey: [...catalogKey, 'products', 'detail', productId],
    enabled: productId !== null,
    queryFn: ({ signal }) =>
      unwrap(api.GET('/api/v1/catalog/products/{productId}', { signal, params: { path: { productId: productId ?? '' } } })),
  });
}

/** Unidades en las que se vende: la base y las alternas marcadas para venta. */
export const saleUnits = (detail: ProductDetail | undefined): string[] =>
  detail ? [detail.product.baseUnit, ...detail.units.filter((u) => u.isActive && u.forSale).map((u) => u.unit)] : [];

/** De quién es un código leído. Cada lectura pregunta de nuevo: no es un dato que se guarde. */
export const useFindBarcode = () =>
  useMutation({
    mutationFn: (code: string) => unwrap(api.GET('/api/v1/catalog/products/by-barcode', { params: { query: { code } } })),
    meta: { suppressErrorToast: true },
  });

export function usePriceLists() {
  return useQuery({
    queryKey: [...catalogKey, 'price-lists'],
    queryFn: ({ signal }) => unwrap(api.GET('/api/v1/catalog/price-lists', { signal })),
  });
}

export interface PriceFilter {
  priceListId?: string;
  productId?: string;
  /** Solo los que rigen ese día; vacío, todo el historial. */
  on: string;
}

export const fetchPrices = (
  { on, ...filter }: PriceFilter,
  { cursor, limit, filters }: DataTableQuery,
  signal: AbortSignal,
): Promise<CursorPage<PriceRow>> =>
  unwrap(
    api.GET('/api/v1/catalog/prices', {
      signal,
      params: {
        query: {
          ...filter,
          Limit: limit,
          ...(on ? { on } : {}),
          ...(cursor ? { Cursor: cursor } : {}),
          ...(filters['q'] ? { search: filters['q'] } : {}),
        },
      },
    }),
  );

export interface PriceQuestion {
  productId: string;
  unit: string;
  quantity: string;
  currency: string;
  date: string;
  partyId?: string;
}

export function useResolvedPrice(question: PriceQuestion | null) {
  return useQuery({
    queryKey: [...catalogKey, 'prices', 'resolve', question],
    enabled: question !== null,
    placeholderData: keepPreviousData,
    queryFn: ({ signal }) => unwrap(api.GET('/api/v1/catalog/prices/resolve', { signal, params: { query: question! } })),
  });
}

/** El error lo muestra el formulario. Un cambio alcanza a variantes, kits y precios: se vuelve a leer todo. */
function useSave<TVariables extends object, TData>(
  save: (variables: TVariables, headers: ReturnType<typeof idempotencyHeaders>) => Promise<TData>,
) {
  const queryClient = useQueryClient();
  return useIdempotentMutation({
    mutationFn: (variables: TVariables, key) => save(variables, idempotencyHeaders(key)),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: catalogKey }),
    meta: { suppressErrorToast: true },
  });
}

/** Quitar se confirma en un diálogo que ya se cerró: el error sale como aviso. */
function useRemove(remove: (id: string, headers: ReturnType<typeof idempotencyHeaders>) => Promise<unknown>) {
  const queryClient = useQueryClient();
  return useIdempotentMutation({
    mutationFn: ({ id }: { id: string }, key) => remove(id, idempotencyHeaders(key)),
    onSettled: () => queryClient.invalidateQueries({ queryKey: catalogKey }),
  });
}

export const useCreateUnit = () =>
  useSave((body: Schemas['CreateUnitRequest'], headers) => unwrap(api.POST('/api/v1/catalog/uoms', { body, headers })));

export const useUpdateUnit = () =>
  useSave(({ id, ...body }: { id: string } & Schemas['UpdateUnitRequest'], headers) =>
    unwrap(api.PUT('/api/v1/catalog/uoms/{unitId}', { params: { path: { unitId: id } }, body, headers })),
  );

export const useSaveCategory = () =>
  useSave(({ id, ...body }: { id: string | null } & Schemas['SaveCategoryRequest'], headers) =>
    id === null
      ? unwrap(api.POST('/api/v1/catalog/categories', { body, headers }))
      : unwrap(api.PUT('/api/v1/catalog/categories/{categoryId}', { params: { path: { categoryId: id } }, body, headers })),
  );

export const useCreateProduct = () =>
  useSave((body: Schemas['CreateProductRequest'], headers) => unwrap(api.POST('/api/v1/catalog/products', { body, headers })));

export const useUpdateProduct = () =>
  useSave(({ id, ...body }: { id: string } & Schemas['UpdateProductRequest'], headers) =>
    unwrap(api.PUT('/api/v1/catalog/products/{productId}', { params: { path: { productId: id } }, body, headers })),
  );

export const useSaveProductUnit = (productId: string) =>
  useSave(({ unit, ...body }: { unit: string } & Schemas['SaveProductUnitRequest'], headers) =>
    unwrap(api.PUT('/api/v1/catalog/products/{productId}/uoms/{unit}', { params: { path: { productId, unit } }, body, headers })),
  );

export const useAddBarcode = (productId: string) =>
  useSave((body: Schemas['AddBarcodeRequest'], headers) =>
    unwrap(api.POST('/api/v1/catalog/products/{productId}/barcodes', { params: { path: { productId } }, body, headers })),
  );

export const useRemoveBarcode = (productId: string) =>
  useRemove((barcodeId, headers) =>
    unwrap(api.DELETE('/api/v1/catalog/products/{productId}/barcodes/{barcodeId}', { params: { path: { productId, barcodeId } }, headers })),
  );

export const useSaveVariant = (productId: string) =>
  useSave(({ id, ...body }: { id: string | null } & Schemas['SaveVariantRequest'], headers) => {
    if (id === null) return unwrap(api.POST('/api/v1/catalog/products/{productId}/variants', { params: { path: { productId } }, body, headers }));
    const path = { productId, variantId: id };
    return unwrap(api.PUT('/api/v1/catalog/products/{productId}/variants/{variantId}', { params: { path }, body, headers }));
  });

export const useSaveComponent = (productId: string) =>
  useSave(({ componentId, ...body }: { componentId: string } & Schemas['SaveKitComponentRequest'], headers) => {
    const path = { productId, componentId };
    return unwrap(api.PUT('/api/v1/catalog/products/{productId}/components/{componentId}', { params: { path }, body, headers }));
  });

export const useRemoveComponent = (productId: string) =>
  useRemove((componentId, headers) => {
    const path = { productId, componentId };
    return unwrap(api.DELETE('/api/v1/catalog/products/{productId}/components/{componentId}', { params: { path }, headers }));
  });

export const useCreatePriceList = () =>
  useSave((body: Schemas['CreatePriceListRequest'], headers) => unwrap(api.POST('/api/v1/catalog/price-lists', { body, headers })));

export const useUpdatePriceList = () =>
  useSave(({ id, ...body }: { id: string } & Schemas['UpdatePriceListRequest'], headers) =>
    unwrap(api.PUT('/api/v1/catalog/price-lists/{priceListId}', { params: { path: { priceListId: id } }, body, headers })),
  );

export const useRegisterPrice = () =>
  useSave((body: Schemas['RegisterPriceRequest'], headers) => unwrap(api.POST('/api/v1/catalog/prices', { body, headers })));

export const useEndPrice = () =>
  useSave(({ id, ...body }: { id: string } & Schemas['EndPriceRequest'], headers) =>
    unwrap(api.PUT('/api/v1/catalog/prices/{priceId}', { params: { path: { priceId: id } }, body, headers })),
  );

export const useVoidPrice = () =>
  useRemove((priceId, headers) => unwrap(api.DELETE('/api/v1/catalog/prices/{priceId}', { params: { path: { priceId } }, headers })));
