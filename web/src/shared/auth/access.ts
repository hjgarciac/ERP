import type { QueryClient } from '@tanstack/react-query';
import { isAccessDenied, meQueryOptions, type CurrentIdentity } from './me';
import { ApiError } from '@/shared/api/problem';

/** Lo que hace falta para abrir una pantalla: lo mismo que exige su endpoint en la Api. */
export interface ScreenAccess {
  permission: string;
  /** Interruptor técnico que además debe estar encendido. */
  flag?: string;
}

export const catalogProductsRead = 'catalog.products.read';

const allows = (me: CurrentIdentity, { permission, flag }: ScreenAccess): boolean =>
  me.permissions.includes(permission) && (flag === undefined || me.flags.includes(flag));

/**
 * Guarda de ruta: escribir la dirección a mano no abre lo que el menú no muestra. Usa la identidad ya cargada, pero antes de
 * negar vuelve a preguntar, por si acaban de dar el permiso.
 */
export function requireAccess(access: ScreenAccess) {
  return async ({ context: { queryClient } }: { context: { queryClient: QueryClient } }): Promise<void> => {
    try {
      const known = queryClient.getQueryData(meQueryOptions.queryKey) !== undefined;
      if (allows(await queryClient.ensureQueryData({ ...meQueryOptions, revalidateIfStale: true }), access)) return;
      if (known && allows(await queryClient.fetchQuery({ ...meQueryOptions, staleTime: 0 }), access)) return;
    } catch (error) {
      // Sin acceso a nada: lo explica la carcasa.
      if (isAccessDenied(error)) return;
      throw error;
    }
    throw new ApiError(403, { status: 403, code: 'client.screen_forbidden' });
  };
}
