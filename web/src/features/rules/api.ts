import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { api, idempotencyHeaders, unwrap } from '@/shared/api/client';
import type { components } from '@/shared/api/schema.gen';
import { useIdempotentMutation } from '@/shared/api/useIdempotentMutation';
import type { CursorPage, DataTableQuery } from '@/shared/ui/data-table/types';

export type RuleSetSummary = components['schemas']['RuleSetSummaryResponse'];
export type RuleSetVersion = components['schemas']['RuleSetVersionResponse'];
export type VersionSummary = components['schemas']['RuleSetVersionSummaryResponse'];
export type Rule = components['schemas']['RuleResponse'];
export type RuleDefinition = components['schemas']['RuleDefinitionResponse'];
export type RuleField = components['schemas']['RuleFieldResponse'];
export type ValueUnit = components['schemas']['ValueUnitResponse'];
export type Simulation = components['schemas']['SimulationResponse'];
export type SimulationCase = components['schemas']['SimulationCaseResponse'];
export type ConditionTrace = components['schemas']['ConditionTraceResponse'];
export type RuleContent = Omit<components['schemas']['SaveRuleRequest'], 'rowVersion'>;

export const permissions = {
  read: 'rules.sets.read',
  manage: 'rules.sets.manage',
  publish: 'rules.sets.publish',
} as const;

const rulesKey = ['rules'] as const;
export const setListKey = [...rulesKey, 'sets'] as const;
export const unitListKey = [...rulesKey, 'units'] as const;
const versionKey = (versionId: string) => [...rulesKey, 'version', versionId] as const;
const historyKey = (code: string) => [...rulesKey, 'history', code] as const;

const pageQuery = ({ cursor, limit, filters }: DataTableQuery) => ({
  Limit: limit,
  ...(cursor ? { Cursor: cursor } : {}),
  ...(filters['q'] ? { search: filters['q'] } : {}),
});

export async function fetchRuleSets(query: DataTableQuery, signal: AbortSignal): Promise<CursorPage<RuleSetSummary>> {
  return unwrap(api.GET('/api/v1/rules/sets', { signal, params: { query: pageQuery(query) } }));
}

export async function fetchUnits(query: DataTableQuery, signal: AbortSignal): Promise<CursorPage<ValueUnit>> {
  return unwrap(api.GET('/api/v1/rules/value-units', { signal, params: { query: pageQuery(query) } }));
}

/** Tipos de conjuntos. Cambian al desplegar, no durante la sesión. */
export function useDefinitions() {
  return useQuery({
    queryKey: [...rulesKey, 'definitions'],
    queryFn: async ({ signal }) => (await unwrap(api.GET('/api/v1/rules/definitions', { signal }))).items,
    staleTime: Infinity,
  });
}

/** Códigos de las unidades de valor que hay, para ofrecerlos en las condiciones. */
export function useUnitCodes() {
  return useQuery({
    queryKey: [...unitListKey, 'codes'],
    queryFn: async ({ signal }) => {
      const codes = new Set<string>();
      let cursor: string | null = null;
      do {
        const page: CursorPage<ValueUnit> = await fetchUnits({ cursor, limit: 200, sort: null, filters: {} }, signal);
        page.items.forEach((unit) => codes.add(unit.code));
        cursor = page.nextCursor;
      } while (cursor);
      return [...codes];
    },
  });
}

export function useRuleSetVersion(versionId: string) {
  return useQuery({
    queryKey: versionKey(versionId),
    queryFn: ({ signal }) => unwrap(api.GET('/api/v1/rules/versions/{versionId}', { signal, params: { path: { versionId } } })),
  });
}

/** Las últimas versiones de un conjunto, de la más reciente a la más antigua. */
export function useHistory(code: string) {
  return useQuery({
    queryKey: historyKey(code),
    queryFn: async ({ signal }) =>
      (await unwrap(api.GET('/api/v1/rules/sets/{code}/versions', { signal, params: { path: { code }, query: { Limit: 50 } } }))).items,
  });
}

/** Deja en pantalla la versión que devolvió la escritura, con su `rowVersion` nuevo. */
function useStoreVersion() {
  const queryClient = useQueryClient();
  return (version: RuleSetVersion) => {
    queryClient.setQueryData(versionKey(version.id), version);
    void queryClient.invalidateQueries({ queryKey: setListKey });
    void queryClient.invalidateQueries({ queryKey: historyKey(version.code) });
  };
}

export function useCreateRuleSet() {
  const store = useStoreVersion();
  return useIdempotentMutation({
    mutationFn: (body: components['schemas']['CreateRuleSetRequest'], key) =>
      unwrap(api.POST('/api/v1/rules/sets', { body, headers: idempotencyHeaders(key) })),
    onSuccess: store,
    meta: { suppressErrorToast: true },
  });
}

export function useCreateDraft() {
  const store = useStoreVersion();
  return useIdempotentMutation({
    mutationFn: ({ code }: { code: string }, key) =>
      unwrap(api.POST('/api/v1/rules/sets/{code}/draft', { params: { path: { code } }, headers: idempotencyHeaders(key) })),
    onSuccess: store,
  });
}

export type VersionChange =
  | { kind: 'rename'; name: string }
  | { kind: 'saveRule'; ruleId: string | null; rule: RuleContent }
  | { kind: 'removeRule'; ruleId: string }
  | { kind: 'publish'; reason: string };

/** Cambios sobre un borrador. Todos llevan el `rowVersion` leído: si otra persona lo cambió, se rechazan. */
export function useChangeVersion({ id: versionId, rowVersion }: RuleSetVersion) {
  const store = useStoreVersion();
  return useIdempotentMutation({
    mutationFn: (change: VersionChange, key) => {
      const headers = idempotencyHeaders(key);
      switch (change.kind) {
        case 'rename':
          return unwrap(
            api.PUT('/api/v1/rules/versions/{versionId}', {
              params: { path: { versionId } },
              body: { name: change.name, rowVersion },
              headers,
            }),
          );
        case 'saveRule':
          return change.ruleId === null
            ? unwrap(
                api.POST('/api/v1/rules/versions/{versionId}/rules', {
                  params: { path: { versionId } },
                  body: { ...change.rule, rowVersion },
                  headers,
                }),
              )
            : unwrap(
                api.PUT('/api/v1/rules/versions/{versionId}/rules/{ruleId}', {
                  params: { path: { versionId, ruleId: change.ruleId } },
                  body: { ...change.rule, rowVersion },
                  headers,
                }),
              );
        case 'removeRule':
          return unwrap(
            api.DELETE('/api/v1/rules/versions/{versionId}/rules/{ruleId}', {
              params: { path: { versionId, ruleId: change.ruleId }, query: { rowVersion } },
              headers,
            }),
          );
        case 'publish':
          return unwrap(
            api.POST('/api/v1/rules/versions/{versionId}/publication', {
              params: { path: { versionId } },
              body: { reason: change.reason, rowVersion },
              headers,
            }),
          );
      }
    },
    onSuccess: store,
    meta: { suppressErrorToast: true },
  });
}

export function useDiscardDraft({ id: versionId, code, rowVersion }: RuleSetVersion) {
  const queryClient = useQueryClient();
  return useIdempotentMutation({
    mutationFn: (_: object, key) =>
      unwrap(
        api.DELETE('/api/v1/rules/versions/{versionId}', {
          params: { path: { versionId }, query: { rowVersion } },
          headers: idempotencyHeaders(key),
        }),
      ),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: setListKey });
      void queryClient.invalidateQueries({ queryKey: historyKey(code) });
    },
  });
}

export function useSimulate(versionId: string) {
  return useMutation({
    mutationFn: (cases: { name: string; date: string; context: Record<string, unknown>; unitValues?: Record<string, string> }[]) =>
      unwrap(api.POST('/api/v1/rules/versions/{versionId}/simulation', { params: { path: { versionId } }, body: { cases } })),
    meta: { suppressErrorToast: true },
  });
}

function useRefreshUnits() {
  const queryClient = useQueryClient();
  return () => queryClient.invalidateQueries({ queryKey: unitListKey });
}

export interface UnitContent {
  code: string;
  validFrom: string | null;
  validTo: string | null;
  value: string | null;
  /** Moneda y tipo de la tasa a la que está ligada; los dos o ninguno. */
  rateCurrency: string | null;
  rateType: string | null;
}

/** Sin `existing`, la crea. */
export function useSaveUnit(existing: ValueUnit | null) {
  return useIdempotentMutation({
    mutationFn: ({ code, ...period }: UnitContent, key) =>
      existing
        ? unwrap(
            api.PUT('/api/v1/rules/value-units/{unitId}', {
              params: { path: { unitId: existing.id } },
              body: { ...period, rowVersion: existing.rowVersion },
              headers: idempotencyHeaders(key),
            }),
          )
        : unwrap(api.POST('/api/v1/rules/value-units', { body: { code, ...period }, headers: idempotencyHeaders(key) })),
    onSuccess: useRefreshUnits(),
    meta: { suppressErrorToast: true },
  });
}

export function useRemoveUnit() {
  return useIdempotentMutation({
    mutationFn: ({ id: unitId, rowVersion }: ValueUnit, key) =>
      unwrap(
        api.DELETE('/api/v1/rules/value-units/{unitId}', {
          params: { path: { unitId }, query: { rowVersion } },
          headers: idempotencyHeaders(key),
        }),
      ),
    onSettled: useRefreshUnits(),
  });
}
