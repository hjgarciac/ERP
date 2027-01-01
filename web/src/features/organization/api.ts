import { useInfiniteQuery, useQuery, useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { api, idempotencyHeaders, unwrap } from '@/shared/api/client';
import type { components } from '@/shared/api/schema.gen';
import { useIdempotentMutation } from '@/shared/api/useIdempotentMutation';
import { organizationKey } from '@/shared/layout/org';
import type { CursorPage, DataTableQuery } from '@/shared/ui/data-table/types';

type Schemas = components['schemas'];
export type Company = Schemas['CompanyResponse'];
export type CompanyAttribute = Schemas['CompanyAttributeResponse'];
export type Branch = Schemas['BranchResponse'];
export type Warehouse = Schemas['WarehouseResponse'];
export type Location = Schemas['LocationResponse'];
export type NumberingSeries = Schemas['NumberingSeriesResponse'];

export const permissions = {
  structureRead: 'organization.structure.read',
  companiesManage: 'organization.companies.manage',
  branchesManage: 'organization.branches.manage',
  warehousesManage: 'organization.warehouses.manage',
  locationsManage: 'organization.locations.manage',
  numberingRead: 'organization.numbering.read',
  numberingManage: 'organization.numbering.manage',
} as const;

export const warehouseTypes = ['normal', 'transit', 'virtual'] as const;

export const keys = {
  options: [...organizationKey, 'options'] as const,
  companies: [...organizationKey, 'companies'] as const,
  branches: [...organizationKey, 'branches'] as const,
  warehouses: [...organizationKey, 'warehouses'] as const,
  locations: [...organizationKey, 'locations'] as const,
  series: [...organizationKey, 'series'] as const,
};

type Page = Pick<DataTableQuery, 'cursor' | 'limit'>;
const paging = ({ cursor, limit }: Page) => ({ Limit: limit, ...(cursor ? { Cursor: cursor } : {}) });

/** Listas para los formularios: países, monedas habilitadas, tipos de documento y paquetes de país, con nombres en el idioma del usuario. */
export function useOrganizationOptions() {
  const { i18n } = useTranslation();
  return useQuery({ queryKey: [...keys.options, i18n.language], queryFn: ({ signal }) => unwrap(api.GET('/api/v1/organization/options', { signal })) });
}

export const fetchCompanies = (page: DataTableQuery, signal: AbortSignal): Promise<CursorPage<Company>> =>
  unwrap(api.GET('/api/v1/organization/companies', { signal, params: { query: paging(page) } }));

export const fetchBranches = (companyId: string, page: DataTableQuery, signal: AbortSignal): Promise<CursorPage<Branch>> =>
  unwrap(api.GET('/api/v1/organization/branches', { signal, params: { query: { ...paging(page), ...(companyId ? { companyId } : {}) } } }));

export const fetchWarehouses = (branchId: string, page: DataTableQuery, signal: AbortSignal): Promise<CursorPage<Warehouse>> =>
  unwrap(api.GET('/api/v1/organization/warehouses', { signal, params: { query: { ...paging(page), ...(branchId ? { branchId } : {}) } } }));

export const fetchSeries = (branchId: string, page: DataTableQuery, signal: AbortSignal): Promise<CursorPage<NumberingSeries>> =>
  unwrap(api.GET('/api/v1/organization/numbering-series', { signal, params: { query: { ...paging(page), ...(branchId ? { branchId } : {}) } } }));

/** Un nivel del árbol: lo que está directamente en el almacén o en otra ubicación. */
export function useLocations(warehouseId: string, parentId: string | null) {
  return useInfiniteQuery({
    queryKey: [...keys.locations, warehouseId, parentId],
    initialPageParam: null as string | null,
    queryFn: ({ signal, pageParam }) =>
      unwrap(
        api.GET('/api/v1/organization/warehouses/{warehouseId}/locations', {
          signal,
          params: { path: { warehouseId }, query: { ...paging({ cursor: pageParam, limit: 100 }), ...(parentId ? { parentId } : {}) } },
        }),
      ),
    getNextPageParam: (last) => last.nextCursor,
  });
}

export function useNumberingAlerts() {
  return useQuery({
    queryKey: [...keys.series, 'alerts'],
    queryFn: async ({ signal }) => (await unwrap(api.GET('/api/v1/organization/numbering-series/alerts', { signal }))).items,
  });
}

/** `id` null = crear. El error lo muestra el formulario. */
function useSave<TVariables extends { id: string | null }>(save: (variables: TVariables, headers: ReturnType<typeof idempotencyHeaders>) => Promise<unknown>) {
  const queryClient = useQueryClient();
  return useIdempotentMutation({
    mutationFn: (variables: TVariables, key) => save(variables, idempotencyHeaders(key)),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: organizationKey }),
    meta: { suppressErrorToast: true },
  });
}

export const useSaveCompany = () =>
  useSave(({ id, ...body }: { id: string | null } & Schemas['SaveCompanyRequest'], headers) =>
    id === null
      ? unwrap(api.POST('/api/v1/organization/companies', { body, headers }))
      : unwrap(api.PUT('/api/v1/organization/companies/{companyId}', { params: { path: { companyId: id } }, body, headers })),
  );

export const useSaveBranch = () =>
  useSave(({ id, companyId, ...body }: { id: string | null; companyId: string } & Schemas['UpdateBranchRequest'], headers) => {
    if (id !== null) return unwrap(api.PUT('/api/v1/organization/branches/{branchId}', { params: { path: { branchId: id } }, body, headers }));
    const { rowVersion: _, ...created } = body;
    return unwrap(api.POST('/api/v1/organization/branches', { body: { companyId, ...created }, headers }));
  });

export const useSaveWarehouse = () =>
  useSave(({ id, branchId, ...body }: { id: string | null; branchId: string } & Schemas['UpdateWarehouseRequest'], headers) => {
    if (id !== null) {
      return unwrap(api.PUT('/api/v1/organization/warehouses/{warehouseId}', { params: { path: { warehouseId: id } }, body, headers }));
    }
    const { rowVersion: _, ...created } = body;
    return unwrap(api.POST('/api/v1/organization/warehouses', { body: { branchId, ...created }, headers }));
  });

export const useSaveLocation = () =>
  useSave(({ id, warehouseId, ...body }: { id: string | null; warehouseId: string } & Schemas['UpdateLocationRequest'], headers) => {
    if (id !== null) return unwrap(api.PUT('/api/v1/organization/locations/{locationId}', { params: { path: { locationId: id } }, body, headers }));
    const { rowVersion: _, ...created } = body;
    return unwrap(
      api.POST('/api/v1/organization/warehouses/{warehouseId}/locations', { params: { path: { warehouseId } }, body: created, headers }),
    );
  });

/** Cómo saldría el siguiente número si se emitiera en esa fecha (AAAA-MM-DD). */
export function nextNumberText(series: NumberingSeries, date: string): string {
  const period = { year: date.slice(0, 4), year_month: date.slice(0, 7).replace('-', '') }[series.numberPeriod ?? ''] ?? '';
  return `${series.prefix}${period}${String(series.nextNumber).padStart(Number(series.numberDigits ?? 0), '0')}`;
}

export const useSaveSeries = () =>
  useSave(({ id, ...body }: { id: string | null } & Schemas['SaveNumberingSeriesRequest'], headers) =>
    id === null
      ? unwrap(api.POST('/api/v1/organization/numbering-series', { body, headers }))
      : unwrap(api.PUT('/api/v1/organization/numbering-series/{seriesId}', { params: { path: { seriesId: id } }, body, headers })),
  );
