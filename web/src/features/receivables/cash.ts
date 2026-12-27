import { useQueryClient } from '@tanstack/react-query';
import { toDecimal } from './amounts';
import { receivablesKey } from './api';
import { api, idempotencyHeaders, unwrap } from '@/shared/api/client';
import type { components } from '@/shared/api/schema.gen';
import { useIdempotentMutation } from '@/shared/api/useIdempotentMutation';
import type { CursorPage, DataTableQuery } from '@/shared/ui/data-table/types';

type Schemas = components['schemas'];

export type CashRegister = Schemas['CashRegisterResponse'];
export type CashSession = Schemas['CashSessionResponse'];
export type CashSessionSummary = Schemas['CashSessionSummaryResponse'];
export type CashAmount = Schemas['CashAmountRequest'];
export type CashMovementInput = Schemas['CashMovementRequest'];

/** Lo que admite cada sentido. */
export const cashConcepts = { in: ['replenishment', 'other'], out: ['bank_deposit', 'expense', 'other'] } as const;
export type CashDirection = keyof typeof cashConcepts;

/** Efectivo en una moneda, tal como se va escribiendo. */
export interface CashLine {
  key: number;
  currency: string;
  amount: string;
}

export const cashLines = (currencies: readonly string[]): CashLine[] => currencies.map((currency, key) => ({ key, currency, amount: '' }));

export const toCashAmounts = (lines: readonly CashLine[]): CashAmount[] => lines.map((l) => ({ currency: l.currency, amount: toDecimal(l.amount) }));

export const sessionStatuses = ['open', 'pending_review', 'reviewed', 'closed'] as const;

export const cashKey = [...receivablesKey, 'cash'] as const;
export const registersKey = [...cashKey, 'registers'] as const;
export const sessionsKey = [...cashKey, 'sessions'] as const;
export const currentSessionKey = [...cashKey, 'current'] as const;

const base = '/api/v1/receivables';

/** Con `active`, solo las que se pueden abrir. */
export const fetchRegisters = (
  branchId: string | undefined,
  { cursor, limit, active }: Pick<DataTableQuery, 'cursor' | 'limit'> & { active?: boolean },
  signal: AbortSignal,
): Promise<CursorPage<CashRegister>> =>
  unwrap(
    api.GET(`${base}/cash-registers`, {
      signal,
      params: { query: { Limit: limit, ...(cursor ? { Cursor: cursor } : {}), ...(branchId ? { branchId } : {}), ...(active === undefined ? {} : { active }) } },
    }),
  );

export interface RegisterDraft {
  id: string | null;
  branchId: string;
  code: string;
  name: string;
  isActive: boolean;
  rowVersion: CashRegister['rowVersion'] | null;
}

export function useSaveRegister() {
  const queryClient = useQueryClient();
  return useIdempotentMutation({
    meta: { suppressErrorToast: true },
    mutationFn: ({ id, branchId, rowVersion, ...body }: RegisterDraft, key: string): Promise<CashRegister> => {
      const headers = idempotencyHeaders(key);
      return id === null
        ? unwrap(api.POST(`${base}/cash-registers`, { headers, body: { ...body, branchId } }))
        : unwrap(api.PUT(`${base}/cash-registers/{id}`, { headers, params: { path: { id } }, body: { ...body, rowVersion } }));
    },
    onSuccess: () => queryClient.invalidateQueries({ queryKey: cashKey }),
  });
}

export const fetchSessions = (
  branchId: string | undefined,
  { cursor, limit, filters }: Pick<DataTableQuery, 'cursor' | 'limit' | 'filters'>,
  signal: AbortSignal,
): Promise<CursorPage<CashSessionSummary>> =>
  unwrap(
    api.GET(`${base}/cash-sessions`, {
      signal,
      params: {
        query: {
          Limit: limit,
          ...(cursor ? { Cursor: cursor } : {}),
          ...(branchId ? { branchId } : {}),
          ...(filters['status'] ? { status: filters['status'] } : {}),
        },
      },
    }),
  );

export const fetchSession = (id: string, signal: AbortSignal): Promise<CashSession> =>
  unwrap(api.GET(`${base}/cash-sessions/{id}`, { signal, params: { path: { id } } }));

/** El turno abierto de quien pregunta; `null` si no tiene (la Api responde 204). */
export const fetchCurrentSession = async (signal: AbortSignal): Promise<CashSession | null> =>
  (await unwrap(api.GET(`${base}/cash-sessions/current`, { signal }))) || null;

/** Tras un error también se vuelve a leer: casi siempre es que otra persona, u otra pestaña, se adelantó. */
function useCashMutation<TVariables extends object>(mutationFn: (variables: TVariables, key: string) => Promise<CashSession>) {
  const queryClient = useQueryClient();
  return useIdempotentMutation({
    meta: { suppressErrorToast: true },
    mutationFn,
    onSettled: () => queryClient.invalidateQueries({ queryKey: cashKey }),
  });
}

export const useOpenSession = () =>
  useCashMutation((body: { registerId: string; opening: CashAmount[] }, key) =>
    unwrap(api.POST(`${base}/cash-sessions`, { headers: idempotencyHeaders(key), body })),
  );

export const useMoveCash = (id: string) =>
  useCashMutation((body: CashMovementInput, key) =>
    unwrap(api.POST(`${base}/cash-sessions/{id}/movements`, { headers: idempotencyHeaders(key), params: { path: { id } }, body })),
  );

export const useCloseSession = (id: string) =>
  useCashMutation((body: { counts: CashAmount[]; note: string | null }, key) =>
    unwrap(api.POST(`${base}/cash-sessions/{id}/close`, { headers: idempotencyHeaders(key), params: { path: { id } }, body })),
  );

export const useReviewSession = (id: string) =>
  useCashMutation((body: { note: string }, key) =>
    unwrap(api.POST(`${base}/cash-sessions/{id}/review`, { headers: idempotencyHeaders(key), params: { path: { id } }, body })),
  );
