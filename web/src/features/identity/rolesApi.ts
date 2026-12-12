import { useQuery, useQueryClient } from '@tanstack/react-query';
import { usersKey } from './api';
import { api, idempotencyHeaders, unwrap } from '@/shared/api/client';
import type { components } from '@/shared/api/schema.gen';
import { useIdempotentMutation } from '@/shared/api/useIdempotentMutation';
import { meQueryKey } from '@/shared/auth/me';
import i18n from '@/shared/i18n';
import type { CursorPage, DataTableQuery } from '@/shared/ui/data-table/types';
import { toast } from '@/shared/ui/toast-store';

export type Role = components['schemas']['RoleResponse'];
export type RoleSummary = components['schemas']['RoleSummaryResponse'];
export type RoleLimit = components['schemas']['RoleLimitDto'];
export type RoleContent = components['schemas']['CreateRoleRequest'];
export type AccessCatalog = components['schemas']['AccessCatalogResponse'];
export type AssignRole = components['schemas']['AssignRoleRequest'];
export type UserRole = components['schemas']['UserRoleResponse'];

const rolesKey = ['identity', 'roles'] as const;
export const roleListKey = [...rolesKey, 'list'] as const;
const roleKey = (roleId: string) => [...rolesKey, 'detail', roleId] as const;
const userRolesKey = (userId: string) => [...usersKey, 'detail', userId, 'roles'] as const;

export async function fetchRoles({ cursor, limit, filters }: DataTableQuery, signal: AbortSignal): Promise<CursorPage<RoleSummary>> {
  return unwrap(
    api.GET('/api/v1/identity/roles', {
      signal,
      params: { query: { Limit: limit, ...(cursor ? { Cursor: cursor } : {}), ...(filters['q'] ? { search: filters['q'] } : {}) } },
    }),
  );
}

export function usePredefinedRoles() {
  return useQuery({
    queryKey: [...rolesKey, 'predefined'],
    queryFn: ({ signal }) => unwrap(api.GET('/api/v1/identity/roles/predefined', { signal })),
  });
}

/** Todos los que se pueden asignar: los predefinidos y los del tenant. */
export function useAssignableRoles() {
  return useQuery({
    queryKey: [...roleListKey, 'assignable'],
    queryFn: async ({ signal }) => {
      const roles = [...(await unwrap(api.GET('/api/v1/identity/roles/predefined', { signal }))).items];
      let cursor: string | null = null;
      do {
        const page: CursorPage<RoleSummary> = await fetchRoles({ cursor, limit: 200, sort: null, filters: {} }, signal);
        roles.push(...page.items);
        cursor = page.nextCursor;
      } while (cursor);
      return roles;
    },
  });
}

/** Permisos y restricciones que se pueden poner en un rol. Cambian al desplegar, no durante la sesión. */
export function useAccessCatalog() {
  return useQuery({
    queryKey: ['identity', 'access-catalog'],
    queryFn: ({ signal }) => unwrap(api.GET('/api/v1/identity/permissions', { signal })),
    staleTime: Infinity,
  });
}

export function useRole(roleId: string | undefined) {
  return useQuery({
    queryKey: roleKey(roleId ?? ''),
    queryFn: ({ signal }) => unwrap(api.GET('/api/v1/identity/roles/{roleId}', { signal, params: { path: { roleId: roleId ?? '' } } })),
    enabled: roleId !== undefined,
  });
}

/** Sin `existing`, lo crea. */
export function useSaveRole(existing: Role | undefined) {
  const queryClient = useQueryClient();
  return useIdempotentMutation({
    mutationFn: (content: RoleContent, key) =>
      existing
        ? unwrap(
            api.PUT('/api/v1/identity/roles/{roleId}', {
              params: { path: { roleId: existing.id } },
              body: { ...content, version: existing.version },
              headers: idempotencyHeaders(key),
            }),
          )
        : unwrap(api.POST('/api/v1/identity/roles', { body: content, headers: idempotencyHeaders(key) })),
    onSuccess: (role) => {
      // Aquí y no en mutate(): la versión nueva desmonta el formulario que lo llamó.
      toast({ variant: 'success', title: i18n.t('access:roles.saved', { name: role.name }) });
      queryClient.setQueryData(roleKey(role.id), role);
      void queryClient.invalidateQueries({ queryKey: roleListKey });
      // Puede ser un rol propio: el menú y los botones dependen de ello.
      void queryClient.invalidateQueries({ queryKey: meQueryKey, exact: true });
    },
    meta: { suppressErrorToast: true },
  });
}

export function useDeleteRole() {
  const queryClient = useQueryClient();
  return useIdempotentMutation({
    mutationFn: ({ roleId }: { roleId: string }, key) =>
      unwrap(api.DELETE('/api/v1/identity/roles/{roleId}', { params: { path: { roleId } }, headers: idempotencyHeaders(key) })),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: roleListKey }),
  });
}

export function useUserRoles(userId: string) {
  return useQuery({
    queryKey: userRolesKey(userId),
    queryFn: ({ signal }) => unwrap(api.GET('/api/v1/identity/users/{userId}/roles', { signal, params: { path: { userId } } })),
  });
}

function useRefreshUserRoles() {
  const queryClient = useQueryClient();
  return () => {
    // Todo lo del usuario: el rol de administrador también sale en su ficha y en la lista.
    void queryClient.invalidateQueries({ queryKey: usersKey });
    void queryClient.invalidateQueries({ queryKey: meQueryKey, exact: true });
  };
}

export function useAssignRole(userId: string) {
  const refresh = useRefreshUserRoles();
  return useIdempotentMutation({
    mutationFn: (body: AssignRole, key) =>
      unwrap(api.POST('/api/v1/identity/users/{userId}/roles', { params: { path: { userId } }, body, headers: idempotencyHeaders(key) })),
    onSuccess: refresh,
    meta: { suppressErrorToast: true },
  });
}

export function useUnassignRole(userId: string) {
  const refresh = useRefreshUserRoles();
  return useIdempotentMutation({
    mutationFn: ({ assignmentId }: { assignmentId: string }, key) =>
      unwrap(
        api.DELETE('/api/v1/identity/users/{userId}/roles/{assignmentId}', {
          params: { path: { userId, assignmentId } },
          headers: idempotencyHeaders(key),
        }),
      ),
    onSettled: refresh,
  });
}
