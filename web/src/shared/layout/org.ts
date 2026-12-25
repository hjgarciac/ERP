import { useQuery } from '@tanstack/react-query';
import { useMemo } from 'react';
import { api, unwrap } from '@/shared/api/client';
import type { components } from '@/shared/api/schema.gen';
import { createStore, useStore } from '@/shared/lib/createStore';
import { storage } from '@/shared/lib/storage';

export type OrgContext = components['schemas']['OrganizationContextResponse'];
export type OrgCompany = components['schemas']['ContextCompanyResponse'];
export type OrgBranch = components['schemas']['ContextBranchResponse'];

/** Todo lo del módulo de organización: al cambiar una sucursal también cambia el selector. */
export const organizationKey = ['organization'] as const;

const KEY = 'erp.org';

export interface OrgSelection {
  companyId: string;
  /** null = la empresa no tiene sucursales activas al alcance del usuario. */
  branchId: string | null;
}

function load(): OrgSelection | null {
  try {
    const parsed = JSON.parse(storage.get(KEY) ?? 'null') as Partial<OrgSelection> | null;
    if (typeof parsed?.companyId === 'string') {
      return { companyId: parsed.companyId, branchId: typeof parsed.branchId === 'string' ? parsed.branchId : null };
    }
  } catch {
    // valor corrupto: se ignora
  }
  return null;
}

const orgStore = createStore<{ selection: OrgSelection | null }>({ selection: load() });

export function setOrgSelection(selection: OrgSelection): void {
  orgStore.set({ selection });
  storage.set(KEY, JSON.stringify(selection));
}

/** Empresas, sucursales y almacenes donde el usuario tiene algún permiso, activos o no. */
export function useOrgContext() {
  return useQuery({
    queryKey: [...organizationKey, 'context'],
    queryFn: ({ signal }) => unwrap(api.GET('/api/v1/organization/context', { signal })),
    // Sin él la carcasa sigue sirviendo: solo falta el selector.
    meta: { suppressErrorToast: true },
  });
}

export interface ActiveOrg {
  company: OrgCompany;
  /** Su `timeZone` decide la fecha de los documentos. */
  branch: OrgBranch | null;
}

/** Lo elegido, si sigue activo y al alcance del usuario; si no, lo primero que lo esté. */
export function resolveActiveOrg(context: OrgContext | undefined, selection: OrgSelection | null): ActiveOrg | null {
  const companies = context?.companies.filter((c) => c.isActive) ?? [];
  const company = companies.find((c) => c.id === selection?.companyId) ?? companies[0];
  if (!context || !company) return null;
  const branches = context.branches.filter((b) => b.companyId === company.id && b.isActive);
  return { company, branch: branches.find((b) => b.id === selection?.branchId) ?? branches[0] ?? null };
}

/** Si ya se sabe la sucursal activa, o que no se podrá saber: antes no hay que pedir lo que se filtra por ella. */
export const useOrgReady = (): boolean => !useOrgContext().isPending;

/** Empresa y sucursal en las que se está trabajando; null mientras cargan o si no hay ninguna. */
export function useActiveOrg(): ActiveOrg | null {
  const context = useOrgContext().data;
  const { selection } = useStore(orgStore);
  return useMemo(() => resolveActiveOrg(context, selection), [context, selection]);
}
