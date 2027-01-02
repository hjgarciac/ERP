import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { api, idempotencyHeaders, unwrap } from '@/shared/api/client';
import type { components } from '@/shared/api/schema.gen';
import { useIdempotentMutation } from '@/shared/api/useIdempotentMutation';
import { menuKey } from '@/shared/layout/menu';
import type { CursorPage, DataTableQuery } from '@/shared/ui/data-table/types';

type Schemas = components['schemas'];
export type PlanCatalog = Schemas['PlanCatalogResponse'];
export type Plan = Schemas['PlanResponse'];
export type Tenant = Schemas['TenantSummaryResponse'];
export type TenantDetail = Schemas['TenantDetailResponse'];
export type TenantFlag = Schemas['TenantFlagResponse'];
export type PlatformFlag = Schemas['FeatureFlagResponse'];
export type Usage = Schemas['TenantUsageResponse'];
export type Parameter = Schemas['ParameterResponse'];
export type MenuSettings = Schemas['MenuSettingsResponse'];
export type MenuSetting = Schemas['MenuSettingResponse'];

export const permissions = {
  parametersRead: 'platform.parameters.read',
  parametersManage: 'platform.parameters.manage',
  usageRead: 'platform.usage.read',
  menuManage: 'platform.menu.manage',
} as const;

export const tenantListKey = ['platform', 'tenants'] as const;
const tenantKey = (tenantId: string) => ['platform', 'tenant', tenantId] as const;
const flagsKey = ['platform', 'flags'] as const;
const parametersKey = ['platform', 'parameters'] as const;
const menuSettingsKey = ['platform', 'menu'] as const;

// ---- Consola de plataforma ----

/** Planes, módulos, funcionalidades y complementos. Solo responde a un operador de la plataforma. */
export function usePlanCatalog() {
  return useQuery({
    queryKey: ['platform', 'plans'],
    queryFn: ({ signal }) => unwrap(api.GET('/api/v1/platform/plans', { signal })),
  });
}

export async function fetchTenants({ cursor, limit, filters }: DataTableQuery, signal: AbortSignal): Promise<CursorPage<Tenant>> {
  return unwrap(
    api.GET('/api/v1/platform/tenants', {
      signal,
      params: { query: { Limit: limit, ...(cursor ? { Cursor: cursor } : {}), ...(filters['q'] ? { search: filters['q'] } : {}) } },
    }),
  );
}

export function useTenant(tenantId: string) {
  return useQuery({
    queryKey: tenantKey(tenantId),
    queryFn: ({ signal }) => unwrap(api.GET('/api/v1/platform/tenants/{tenantId}', { signal, params: { path: { tenantId } } })),
  });
}

export function useTenantUsage(tenantId: string) {
  return useQuery({
    queryKey: [...tenantKey(tenantId), 'usage'],
    queryFn: ({ signal }) => unwrap(api.GET('/api/v1/platform/tenants/{tenantId}/usage', { signal, params: { path: { tenantId } } })),
  });
}

export function useTenantFlags(tenantId: string) {
  return useQuery({
    queryKey: [...tenantKey(tenantId), 'flags'],
    queryFn: ({ signal }) => unwrap(api.GET('/api/v1/platform/tenants/{tenantId}/flags', { signal, params: { path: { tenantId } } })),
  });
}

/** Un cambio del operador en un tenant. */
export type TenantChange =
  | { kind: 'plan'; body: Schemas['ChangePlanRequest'] }
  | { kind: 'addAddOn'; body: Schemas['AddTenantAddOnRequest'] }
  | { kind: 'endAddOn'; itemId: string }
  | { kind: 'addException'; body: Schemas['AddEntitlementExceptionRequest'] }
  | { kind: 'endException'; itemId: string }
  | { kind: 'flag'; flag: string; enabled: boolean | null };

function send(tenantId: string, change: TenantChange, key: string): Promise<unknown> {
  const headers = idempotencyHeaders(key);
  const path = { tenantId };
  switch (change.kind) {
    case 'plan':
      return unwrap(api.PUT('/api/v1/platform/tenants/{tenantId}/plan', { params: { path }, body: change.body, headers }));
    case 'addAddOn':
      return unwrap(api.POST('/api/v1/platform/tenants/{tenantId}/add-ons', { params: { path }, body: change.body, headers }));
    case 'endAddOn':
      return unwrap(
        api.DELETE('/api/v1/platform/tenants/{tenantId}/add-ons/{itemId}', { params: { path: { ...path, itemId: change.itemId } }, headers }),
      );
    case 'addException':
      return unwrap(api.POST('/api/v1/platform/tenants/{tenantId}/exceptions', { params: { path }, body: change.body, headers }));
    case 'endException':
      return unwrap(
        api.DELETE('/api/v1/platform/tenants/{tenantId}/exceptions/{itemId}', {
          params: { path: { ...path, itemId: change.itemId } },
          headers,
        }),
      );
    case 'flag':
      return unwrap(
        api.PUT('/api/v1/platform/tenants/{tenantId}/flags/{flag}', {
          params: { path: { ...path, flag: change.flag } },
          body: { enabled: change.enabled },
          headers,
        }),
      );
  }
}

/** @param inlineErrors El formulario muestra el error: sin toast. */
export function useTenantChange(tenantId: string, inlineErrors = false) {
  const queryClient = useQueryClient();
  return useIdempotentMutation({
    mutationFn: (change: TenantChange, key) => send(tenantId, change, key),
    // También si falla: puede que otro operador ya lo hubiera cambiado.
    onSettled: () =>
      Promise.all([
        queryClient.invalidateQueries({ queryKey: tenantKey(tenantId) }),
        queryClient.invalidateQueries({ queryKey: tenantListKey }),
      ]),
    meta: { suppressErrorToast: inlineErrors },
  });
}

export function usePlatformFlags() {
  return useQuery({ queryKey: flagsKey, queryFn: ({ signal }) => unwrap(api.GET('/api/v1/platform/flags', { signal })) });
}

export function useSetRollout(flag: string) {
  const queryClient = useQueryClient();
  return useIdempotentMutation({
    mutationFn: ({ percentage }: { percentage: number }, key) =>
      unwrap(
        api.PUT('/api/v1/platform/flags/{flag}', { params: { path: { flag } }, body: { percentage }, headers: idempotencyHeaders(key) }),
      ),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ['platform'] }),
  });
}

// ---- Administrador del tenant ----

/** Dónde se fija un parámetro: sin empresa, en todo el tenant; una sucursal va siempre con su empresa. */
export interface ParameterScope {
  companyId: string | null;
  branchId: string | null;
}

const scopeQuery = ({ companyId, branchId }: ParameterScope) => ({
  ...(companyId ? { companyId } : {}),
  ...(branchId ? { branchId } : {}),
});

/** Los parámetros que se pueden fijar en ese nivel, con el valor que rige en él, propio o heredado. */
export function useParameters(scope: ParameterScope) {
  return useQuery({
    queryKey: [...parametersKey, scope],
    queryFn: ({ signal }) => unwrap(api.GET('/api/v1/platform/parameters', { signal, params: { query: scopeQuery(scope) } })),
  });
}

/** Solo los valores puestos en ese mismo nivel. */
export function useParameterHistory(key: string, scope: ParameterScope) {
  return useQuery({
    queryKey: [...parametersKey, scope, key, 'history'],
    queryFn: ({ signal }) =>
      unwrap(api.GET('/api/v1/platform/parameters/{key}/history', { signal, params: { path: { key }, query: scopeQuery(scope) } })),
    // Siempre al abrirlo: otro administrador pudo cambiarlo.
    staleTime: 0,
  });
}

export function useSetParameter(parameter: Parameter, scope: ParameterScope) {
  const queryClient = useQueryClient();
  return useIdempotentMutation({
    /** `null` = quitarlo de este nivel: rige el del nivel superior o el valor por defecto. */
    mutationFn: ({ value }: { value: string | null }, key) =>
      unwrap(
        api.PUT('/api/v1/platform/parameters/{key}', {
          params: { path: { key: parameter.key } },
          body: { ...scope, value, valueId: parameter.valueId },
          headers: idempotencyHeaders(key),
        }),
      ),
    onSettled: () => queryClient.invalidateQueries({ queryKey: parametersKey }),
    meta: { suppressErrorToast: true },
  });
}

export function useOwnUsage() {
  return useQuery({ queryKey: ['platform', 'usage'], queryFn: ({ signal }) => unwrap(api.GET('/api/v1/platform/usage', { signal })) });
}

/** Menú completo del tenant. Se vuelve a pedir al entrar, pero no mientras se edita: no se pisan los cambios sin guardar. */
export function useMenuSettings() {
  const { i18n } = useTranslation();
  return useQuery({
    queryKey: [...menuSettingsKey, i18n.language],
    queryFn: ({ signal }) => unwrap(api.GET('/api/v1/platform/menu', { signal })),
    staleTime: Infinity,
    refetchOnMount: 'always',
  });
}

/** @param onSaved Se llama aunque el formulario ya no exista: guardar lo reinicia con la versión nueva. */
export function useSaveMenu(onSaved: () => void) {
  const queryClient = useQueryClient();
  const { i18n } = useTranslation();
  return useIdempotentMutation({
    mutationFn: (body: Schemas['SaveMenuRequest'], key) =>
      unwrap(api.PUT('/api/v1/platform/menu', { body, headers: idempotencyHeaders(key) })),
    onSuccess: (saved) => {
      onSaved();
      queryClient.setQueryData([...menuSettingsKey, i18n.language], saved);
      return queryClient.invalidateQueries({ queryKey: menuKey });
    },
    meta: { suppressErrorToast: true },
  });
}
