import { queryOptions, useQuery } from '@tanstack/react-query';
import { useCallback } from 'react';
import { api, unwrap } from '@/shared/api/client';
import { ApiError } from '@/shared/api/problem';
import type { components } from '@/shared/api/schema.gen';

export type CurrentIdentity = components['schemas']['CurrentIdentity'];

export const meQueryKey = ['identity', 'me'] as const;

/** Códigos con los que la Api niega TODO el acceso (no un permiso concreto): usuario bloqueado, tenant inactivo... */
const accessDeniedCodes: readonly string[] = [
  'user.blocked',
  'user.not_registered',
  'tenant.missing',
  'tenant.not_found',
  'tenant.inactive',
];

export function isAccessDenied(error: unknown): error is ApiError {
  return error instanceof ApiError && accessDeniedCodes.includes(error.code);
}

export const meQueryOptions = queryOptions({
  queryKey: meQueryKey,
  queryFn: ({ signal }) => unwrap(api.GET('/api/v1/me', { signal })),
  // La pantalla de acceso denegado ya muestra el error.
  meta: { suppressErrorToast: true },
});

/** Usuario de la sesión según la Api: preferencias y permisos (GET /api/v1/me). */
export function useMe() {
  return useQuery(meQueryOptions);
}

/**
 * Comprobador de permisos `modulo.recurso.accion`. Solo decide qué se muestra: quien autoriza es la Api.
 * Mientras la identidad carga, ningún permiso se da por concedido.
 */
export function usePermissions(): (permission: string | undefined) => boolean {
  const permissions = useMe().data?.permissions;
  return useCallback((permission) => permission === undefined || (permissions?.includes(permission) ?? false), [permissions]);
}

/** Interruptores técnicos encendidos para el tenant. Como con los permisos, quien decide es la Api. */
export function useFlags(): (flag: string | undefined) => boolean {
  const flags = useMe().data?.flags;
  return useCallback((flag) => flag === undefined || (flags?.includes(flag) ?? false), [flags]);
}
