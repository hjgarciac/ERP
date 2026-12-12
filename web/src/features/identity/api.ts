import { useQuery, useQueryClient, type QueryKey } from '@tanstack/react-query';
import { api, idempotencyHeaders, unwrap } from '@/shared/api/client';
import type { components } from '@/shared/api/schema.gen';
import { useIdempotentMutation } from '@/shared/api/useIdempotentMutation';
import type { CursorPage, DataTableQuery } from '@/shared/ui/data-table/types';

export type User = components['schemas']['UserResponse'];
export type InviteUser = components['schemas']['InviteUserRequest'];
export type Session = components['schemas']['SessionResponse'];

export const permissions = {
  usersRead: 'identity.users.read',
  usersInvite: 'identity.users.invite',
  usersManage: 'identity.users.manage',
  rolesRead: 'identity.roles.read',
  rolesManage: 'identity.roles.manage',
  rolesAssign: 'identity.roles.assign',
  sessionsRead: 'identity.sessions.read',
  sessionsRevoke: 'identity.sessions.revoke',
  policyRead: 'identity.policy.read',
  policyManage: 'identity.policy.manage',
} as const;

export const usersKey = ['identity', 'users'] as const;
const userKey = (userId: string) => [...usersKey, 'detail', userId] as const;
export const userListKey = [...usersKey, 'list'] as const;
const policyKey = ['identity', 'security-policy'] as const;

export async function fetchUsers({ cursor, limit, sort, filters }: DataTableQuery, signal: AbortSignal): Promise<CursorPage<User>> {
  return unwrap(
    api.GET('/api/v1/identity/users', {
      signal,
      params: {
        query: {
          Limit: limit,
          ...(cursor ? { Cursor: cursor } : {}),
          ...(sort ? { sort: `${sort.direction === 'desc' ? '-' : ''}${sort.columnId}` } : {}),
          ...(filters['q'] ? { search: filters['q'] } : {}),
          ...(filters['status'] ? { status: filters['status'] } : {}),
        },
      },
    }),
  );
}

/** Mientras la cuenta de acceso se sincroniza (segundos), se consulta de nuevo para mostrar el resultado. */
export function useUser(userId: string) {
  return useQuery({
    queryKey: userKey(userId),
    queryFn: ({ signal }) => unwrap(api.GET('/api/v1/identity/users/{userId}', { signal, params: { path: { userId } } })),
    refetchInterval: (query) => (query.state.data?.syncStatus === 'pending' ? 3000 : false),
  });
}

function useStoreUser() {
  const queryClient = useQueryClient();
  return (user: User) => {
    queryClient.setQueryData(userKey(user.id), user);
    void queryClient.invalidateQueries({ queryKey: userListKey });
  };
}

export function useInviteUser() {
  const store = useStoreUser();
  return useIdempotentMutation({
    mutationFn: (body: InviteUser, key) => unwrap(api.POST('/api/v1/identity/users', { body, headers: idempotencyHeaders(key) })),
    onSuccess: store,
    // El formulario muestra el error junto a sus campos.
    meta: { suppressErrorToast: true },
  });
}

export type UserAction = 'block' | 'activate' | 'invitation';

export function useUserAction(userId: string) {
  const store = useStoreUser();
  const queryClient = useQueryClient();
  return useIdempotentMutation({
    mutationFn: ({ action }: { action: UserAction }, key) =>
      unwrap(api.POST(`/api/v1/identity/users/{userId}/${action}`, { params: { path: { userId } }, headers: idempotencyHeaders(key) })),
    onSuccess: store,
    onError: () => {
      // Puede que otro administrador ya lo hubiera cambiado: se muestra el estado real.
      void queryClient.invalidateQueries({ queryKey: userKey(userId) });
    },
  });
}

export function useSecurityPolicy() {
  return useQuery({
    queryKey: policyKey,
    queryFn: ({ signal }) => unwrap(api.GET('/api/v1/identity/security-policy', { signal })),
  });
}

export function useUpdateSecurityPolicy() {
  const queryClient = useQueryClient();
  return useIdempotentMutation({
    mutationFn: (body: { mfaRequired: boolean }, key) =>
      unwrap(api.PUT('/api/v1/identity/security-policy', { body, headers: idempotencyHeaders(key) })),
    onSuccess: (policy) => queryClient.setQueryData(policyKey, policy),
  });
}

/** Origen de las sesiones: las propias o, para un administrador, las de un usuario. */
export interface SessionSource {
  queryKey: QueryKey;
  list: (signal: AbortSignal) => Promise<{ items: Session[] }>;
  /** Sin sessionId: todas (en las propias, todas menos la actual). */
  revoke: (sessionId: string | null, key: string) => Promise<unknown>;
}

export const mySessions: SessionSource = {
  queryKey: ['identity', 'me', 'sessions'],
  list: (signal) => unwrap(api.GET('/api/v1/me/sessions', { signal })),
  revoke: (sessionId, key) =>
    sessionId === null
      ? unwrap(api.DELETE('/api/v1/me/sessions', { headers: idempotencyHeaders(key) }))
      : unwrap(api.DELETE('/api/v1/me/sessions/{sessionId}', { params: { path: { sessionId } }, headers: idempotencyHeaders(key) })),
};

export const userSessions = (userId: string): SessionSource => ({
  queryKey: [...userKey(userId), 'sessions'],
  list: (signal) => unwrap(api.GET('/api/v1/identity/users/{userId}/sessions', { signal, params: { path: { userId } } })),
  revoke: (sessionId, key) =>
    sessionId === null
      ? unwrap(
          api.DELETE('/api/v1/identity/users/{userId}/sessions', { params: { path: { userId } }, headers: idempotencyHeaders(key) }),
        )
      : unwrap(
          api.DELETE('/api/v1/identity/users/{userId}/sessions/{sessionId}', {
            params: { path: { userId, sessionId } },
            headers: idempotencyHeaders(key),
          }),
        ),
});
