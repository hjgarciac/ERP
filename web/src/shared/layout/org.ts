import { createStore, useStore } from '@/shared/lib/createStore';
import { storage } from '@/shared/lib/storage';

/**
 * Empresa y sucursal activas. PLACEHOLDER: hasta que exista el módulo de plataforma, las opciones son fijas y la
 * selección no se envía a la Api. Cuando exista, vendrán de la Api (con alcance del usuario) y la sucursal aportará
 * su zona horaria a shared/i18n/regional.ts.
 */
export interface PlaceholderCompany {
  id: string;
  labelKey: string;
  branches: { id: string; labelKey: string }[];
}

export const placeholderCompanies: PlaceholderCompany[] = [
  {
    id: 'company-1',
    labelKey: 'org.placeholder.company1',
    branches: [
      { id: 'branch-1', labelKey: 'org.placeholder.branchMain' },
      { id: 'branch-2', labelKey: 'org.placeholder.branchNorth' },
    ],
  },
  {
    id: 'company-2',
    labelKey: 'org.placeholder.company2',
    branches: [{ id: 'branch-3', labelKey: 'org.placeholder.branchMain' }],
  },
];

const KEY = 'erp.org';

export interface OrgSelection {
  companyId: string;
  branchId: string;
}

function load(): OrgSelection {
  try {
    const parsed = JSON.parse(storage.get(KEY) ?? 'null') as OrgSelection | null;
    if (parsed && typeof parsed.companyId === 'string' && typeof parsed.branchId === 'string') return parsed;
  } catch {
    // ignorado
  }
  return { companyId: 'company-1', branchId: 'branch-1' };
}

const orgStore = createStore<OrgSelection>(load());

export function setOrgSelection(selection: OrgSelection): void {
  orgStore.set(selection);
  storage.set(KEY, JSON.stringify(selection));
}

export function useOrgSelection(): OrgSelection {
  return useStore(orgStore);
}
