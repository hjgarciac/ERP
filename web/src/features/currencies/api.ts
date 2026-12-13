import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { api, idempotencyHeaders, unwrap } from '@/shared/api/client';
import type { components } from '@/shared/api/schema.gen';
import { useIdempotentMutation } from '@/shared/api/useIdempotentMutation';
import type { CursorPage, DataTableQuery } from '@/shared/ui/data-table/types';

export type Currency = components['schemas']['CurrencyResponse'];
export type RateType = components['schemas']['RateTypeResponse'];
export type ExchangeRate = components['schemas']['ExchangeRateResponse'];
export type ImportResult = components['schemas']['ImportRatesResponse'];

export const permissions = {
  settingsRead: 'currencies.settings.read',
  settingsManage: 'currencies.settings.manage',
  ratesRead: 'currencies.rates.read',
  ratesManage: 'currencies.rates.manage',
} as const;

export const roundings = ['half_up', 'half_even', 'down'] as const;

const currenciesKey = ['currencies'] as const;
const settingsKey = [...currenciesKey, 'settings'] as const;
const rateTypesKey = [...currenciesKey, 'rate-types'] as const;
export const ratesKey = [...currenciesKey, 'rates'] as const;

export interface RateFilter {
  from: string;
  to: string;
  rateType: string;
  dateFrom: string;
  dateTo: string;
}

export function useCurrencies() {
  return useQuery({ queryKey: settingsKey, queryFn: ({ signal }) => unwrap(api.GET('/api/v1/currencies', { signal })) });
}

/** Tipos de tasa, fuentes automáticas y monedas habilitadas. */
export function useRateTypes(enabled = true) {
  return useQuery({
    queryKey: rateTypesKey,
    enabled,
    queryFn: ({ signal }) => unwrap(api.GET('/api/v1/currencies/rate-types', { signal })),
  });
}

export function fetchRates(
  filter: Partial<RateFilter>,
  { cursor, limit }: Pick<DataTableQuery, 'cursor' | 'limit'>,
  signal: AbortSignal,
): Promise<CursorPage<ExchangeRate>> {
  return unwrap(
    api.GET('/api/v1/currencies/rates', {
      signal,
      params: {
        query: {
          Limit: limit,
          ...(cursor ? { Cursor: cursor } : {}),
          ...(filter.from ? { From: filter.from } : {}),
          ...(filter.to ? { To: filter.to } : {}),
          ...(filter.rateType ? { RateType: filter.rateType } : {}),
          ...(filter.dateFrom ? { DateFrom: filter.dateFrom } : {}),
          ...(filter.dateTo ? { DateTo: filter.dateTo } : {}),
        },
      },
    }),
  );
}

/** La última tasa registrada: dice qué monedas interesa ver al entrar. */
export function useLatestRate() {
  return useQuery({
    queryKey: [...ratesKey, 'latest'],
    queryFn: async ({ signal }) => (await fetchRates({}, { cursor: null, limit: 1 }, signal)).items[0] ?? null,
  });
}

/** Puntos del gráfico: las últimas 200 tasas del filtro. */
export function useRateSeries(filter: RateFilter | null) {
  return useQuery({
    queryKey: [...ratesKey, 'series', filter],
    enabled: filter !== null,
    queryFn: ({ signal }) => fetchRates(filter ?? {}, { cursor: null, limit: 200 }, signal),
  });
}

export function useRateHistory(rateId: string) {
  return useQuery({
    queryKey: [...ratesKey, 'history', rateId],
    queryFn: async ({ signal }) =>
      (await unwrap(api.GET('/api/v1/currencies/rates/{rateId}/history', { signal, params: { path: { rateId } } }))).items,
  });
}

export function useRateDocuments(rateId: string) {
  return useQuery({
    queryKey: [...ratesKey, 'documents', rateId],
    queryFn: ({ signal }) =>
      unwrap(api.GET('/api/v1/currencies/rates/{rateId}/documents', { signal, params: { path: { rateId }, query: { Limit: 50 } } })),
  });
}

function useRefresh() {
  const queryClient = useQueryClient();
  return () => queryClient.invalidateQueries({ queryKey: currenciesKey });
}

export function useSaveCurrency() {
  return useIdempotentMutation({
    mutationFn: ({ code, ...body }: { code: string } & components['schemas']['SaveCurrencyRequest'], key) =>
      unwrap(api.PUT('/api/v1/currencies/{code}', { params: { path: { code } }, body, headers: idempotencyHeaders(key) })),
    onSuccess: useRefresh(),
    meta: { suppressErrorToast: true },
  });
}

export function useSaveRateType() {
  return useIdempotentMutation({
    mutationFn: ({ code, ...body }: { code: string } & components['schemas']['SaveRateTypeRequest'], key) =>
      unwrap(api.PUT('/api/v1/currencies/rate-types/{code}', { params: { path: { code } }, body, headers: idempotencyHeaders(key) })),
    onSuccess: useRefresh(),
    meta: { suppressErrorToast: true },
  });
}

export function useRegisterRate() {
  return useIdempotentMutation({
    mutationFn: (body: components['schemas']['RegisterRateRequest'], key) =>
      unwrap(api.POST('/api/v1/currencies/rates', { body, headers: idempotencyHeaders(key) })),
    onSuccess: useRefresh(),
    meta: { suppressErrorToast: true },
  });
}

/** Con `rate` la corrige; sin él, la anula. */
export function useReplaceRate(rateId: string) {
  return useIdempotentMutation({
    mutationFn: ({ rate, reason }: { rate: string | null; reason: string }, key) => {
      const options = { params: { path: { rateId } }, headers: idempotencyHeaders(key) };
      return rate === null
        ? unwrap(api.POST('/api/v1/currencies/rates/{rateId}/annulment', { ...options, body: { reason } }))
        : unwrap(api.POST('/api/v1/currencies/rates/{rateId}/correction', { ...options, body: { rate, reason } }));
    },
    onSuccess: useRefresh(),
    meta: { suppressErrorToast: true },
  });
}

export interface ImportFile {
  content: string;
  decimalSeparator: string;
}

export function useCheckImport() {
  return useMutation({
    mutationFn: (file: ImportFile) =>
      unwrap(
        api.POST('/api/v1/currencies/rates/import', {
          body: { ...file, dryRun: true },
          headers: idempotencyHeaders(crypto.randomUUID()),
        }),
      ),
    meta: { suppressErrorToast: true },
  });
}

export function useImportRates() {
  return useIdempotentMutation({
    mutationFn: (file: ImportFile, key) =>
      unwrap(api.POST('/api/v1/currencies/rates/import', { body: { ...file, dryRun: false }, headers: idempotencyHeaders(key) })),
    onSuccess: useRefresh(),
    meta: { suppressErrorToast: true },
  });
}
