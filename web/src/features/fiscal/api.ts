import { useQuery, useQueryClient } from '@tanstack/react-query';
import { api, idempotencyHeaders, unwrap } from '@/shared/api/client';
import type { components } from '@/shared/api/schema.gen';
import { useIdempotentMutation } from '@/shared/api/useIdempotentMutation';
import type { CursorPage, DataTableQuery } from '@/shared/ui/data-table/types';

type Schemas = components['schemas'];

export type FiscalProvider = Schemas['FiscalProviderResponse'];
export type FiscalConnection = Schemas['FiscalConnectionResponse'];
export type NewFiscalConnection = Schemas['CreateFiscalConnectionRequest'];
export type FiscalConnectionChange = Schemas['UpdateFiscalConnectionRequest'];
export type FiscalDocument = Schemas['FiscalDocumentResponse'];
export type FiscalRound = Schemas['FiscalRoundResponse'];
export type FiscalDelivery = Schemas['FiscalDeliveryResponse'];

export const permissions = {
  connectionRead: 'localization.fiscal_connection.read',
  connectionManage: 'localization.fiscal_connection.manage',
  documentRead: 'localization.fiscal_document.read',
  documentResend: 'localization.fiscal_document.resend',
  documentDeliver: 'localization.fiscal_document.deliver',
  calendarRead: 'localization.fiscal_calendar.read',
  reportExport: 'localization.legal_report.export',
} as const;

/** Estados de una transmisión y, además, la contingencia: se filtra por ella aunque el documento siga en cola. */
export const statuses = ['accepted', 'rejected', 'contingency', 'queued', 'sending', 'pending', 'uncertain', 'blocked', 'failed', 'cancelled'] as const;
export const environments = ['simulated', 'test', 'production'] as const;

const fiscalKey = ['fiscal'] as const;
export const connectionsKey = (companyId: string) => [...fiscalKey, 'connections', companyId] as const;
export const documentsKey = [...fiscalKey, 'documents'] as const;

const base = '/api/v1/localization/fiscal';

/** Cada cuánto se vuelve a preguntar mientras el worker trabaja. */
const POLL_MS = 3000;
/** La bandeja se relee siempre: lo recién emitido aún no está en ella. */
export const INBOX_REFRESH_MS = 10_000;
/** Cuántas veces se busca la transmisión de un documento antes de concluir que no se transmite. */
const MAX_LOOKUPS = 10;

// ---- Conexiones ------------------------------------------------------------------------------------------------------

/** Prueba pedida y la fecha de la anterior: cuando cambia, ya hay resultado. */
export interface RequestedTest {
  id: string;
  previous: string | null;
}

/** Si el worker aún no ha anotado el resultado de esa prueba. */
export function isTesting(connections: FiscalConnection[] | undefined, test: RequestedTest | null): boolean {
  const connection = connections?.find((c) => c.id === test?.id);
  return connection !== undefined && connection.status !== 'closed' && connection.testedAt === test?.previous;
}

/** Con una prueba pedida, se vuelve a leer hasta que tenga resultado. */
export const useConnections = (companyId: string, test: RequestedTest | null) =>
  useQuery({
    queryKey: connectionsKey(companyId),
    queryFn: ({ signal }) => unwrap(api.GET(`${base}/companies/{companyId}/connections`, { signal, params: { path: { companyId } } })),
    enabled: companyId !== '',
    refetchInterval: (query) => (isTesting(query.state.data?.connections, test) ? POLL_MS : false),
  });

/** `id` null = crear. El error lo muestra el formulario. */
export function useSaveConnection(companyId: string) {
  const queryClient = useQueryClient();
  return useIdempotentMutation({
    mutationFn: (input: { id: null; body: NewFiscalConnection } | { id: string; body: FiscalConnectionChange }, key) => {
      const headers = idempotencyHeaders(key);
      return input.id === null
        ? unwrap(api.POST(`${base}/companies/{companyId}/connections`, { params: { path: { companyId } }, body: input.body, headers }))
        : unwrap(api.PUT(`${base}/companies/{companyId}/connections/{id}`, { params: { path: { companyId, id: input.id } }, body: input.body, headers }));
    },
    onSuccess: () => queryClient.invalidateQueries({ queryKey: connectionsKey(companyId) }),
    meta: { suppressErrorToast: true },
  });
}

/** Probar, activar o cerrar. La prueba solo se pide: la hace el worker y su resultado queda en la conexión. */
export function useConnectionAction(companyId: string) {
  const queryClient = useQueryClient();
  return useIdempotentMutation({
    mutationFn: ({ id, action }: { id: string; action: 'test' | 'activate' | 'close' }, key) =>
      unwrap(
        api.POST(`${base}/companies/{companyId}/connections/{id}/${action}`, {
          params: { path: { companyId, id } },
          body: {},
          headers: idempotencyHeaders(key),
        }),
      ),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: connectionsKey(companyId) }),
  });
}

// ---- Bandeja ---------------------------------------------------------------------------------------------------------

/** Última transmisión de cada documento de la empresa, de la más nueva a la más vieja. */
export const fetchFiscalDocuments = (
  companyId: string | undefined,
  { cursor, limit, filters }: Pick<DataTableQuery, 'cursor' | 'limit' | 'filters'>,
  signal: AbortSignal,
): Promise<CursorPage<FiscalDocument>> =>
  unwrap(
    api.GET(`${base}/documents`, {
      signal,
      params: {
        query: {
          Limit: limit,
          ...(cursor ? { Cursor: cursor } : {}),
          ...(companyId ? { companyId } : {}),
          ...(filters['number'] ? { number: filters['number'] } : {}),
          ...(filters['status'] ? { status: filters['status'] } : {}),
          ...(filters['provider'] ? { provider: filters['provider'] } : {}),
          ...(filters['environment'] ? { environment: filters['environment'] } : {}),
        },
      },
    }),
  );

export const useUsedProviders = () =>
  useQuery({
    queryKey: [...documentsKey, 'providers'],
    queryFn: ({ signal }) => unwrap(api.GET(`${base}/documents/providers`, { signal })),
    // Sin ellos la bandeja sigue sirviendo: solo falta ese filtro.
    meta: { suppressErrorToast: true },
  });

/** Lo que el worker o el proveedor resolverán sin que nadie haga nada. */
const isMoving = (status: string | undefined) => status !== undefined && ['queued', 'sending', 'pending', 'uncertain'].includes(status);

export const useFiscalDocument = (id: string) =>
  useQuery({
    queryKey: [...documentsKey, 'detail', id],
    queryFn: ({ signal }) => unwrap(api.GET(`${base}/documents/{id}`, { signal, params: { path: { id } } })),
    refetchInterval: ({ state }) =>
      isMoving(state.data?.document.status) || state.data?.deliveries[0]?.status === 'queued' ? POLL_MS : false,
  });

/** La transmisión de un documento de otro módulo; `null` si no se transmite o si el worker aún no la ha registrado. */
export const useTransmissionOf = (documentId: string, enabled: boolean) =>
  useQuery({
    queryKey: [...documentsKey, 'of', documentId],
    queryFn: async ({ signal }) => (await unwrap(api.GET(`${base}/documents`, { signal, params: { query: { Limit: 1, documentId } } }))).items[0] ?? null,
    enabled,
    refetchInterval: ({ state }) =>
      isMoving(state.data?.status) || (state.data === null && state.dataUpdateCount < MAX_LOOKUPS) ? POLL_MS : false,
    meta: { suppressErrorToast: true },
  });

/** Transmitirlo otra vez al organismo (`resend`) o enviárselo al tercero (`deliver`). Las dos cosas las hace el worker. */
export function useDocumentAction(action: 'resend' | 'deliver') {
  const queryClient = useQueryClient();
  return useIdempotentMutation({
    mutationFn: ({ id }: { id: string }, key) =>
      unwrap(api.POST(`${base}/documents/{id}/${action}`, { params: { path: { id } }, body: {}, headers: idempotencyHeaders(key) })),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: documentsKey }),
    meta: { suppressErrorToast: true },
  });
}

/** Lo que se envió, el archivo legal que devolvió el proveedor o el PDF. */
export const filePath = (roundId: string, file: 'content' | 'receipt' | 'pdf') => `${base}/documents/${roundId}/${file}`;

/** Lo que se puede poner en la dirección para abrir la bandeja ya filtrada. */
export interface FiscalDocumentsSearch {
  number?: string;
  status?: string;
}

export function toFiscalDocumentsSearch(search: Record<string, unknown>): FiscalDocumentsSearch {
  const { number, status } = search;
  return {
    ...(typeof number === 'string' && number.trim() !== '' ? { number: number.trim() } : {}),
    ...(statuses.some((s) => s === status) ? { status: status as string } : {}),
  };
}

// ---- Calendario y reportes legales -----------------------------------------------------------------------------------

export type FiscalDeadline = Schemas['FiscalDeadlineResponse'];
export type LegalReport = Schemas['LegalReportResponse'];

const complianceBase = '/api/v1/localization/companies';

export const useFiscalCalendar = (companyId: string, from: string, to: string) =>
  useQuery({
    queryKey: [...fiscalKey, 'calendar', companyId, from, to],
    queryFn: ({ signal }) =>
      unwrap(api.GET(`${complianceBase}/{companyId}/fiscal-calendar`, { signal, params: { path: { companyId }, query: { from, to } } })),
    enabled: from !== '' && to !== '' && from <= to,
  });

export const useLegalReports = (companyId: string, year: number) =>
  useQuery({
    queryKey: [...fiscalKey, 'reports', companyId, year],
    queryFn: ({ signal }) =>
      unwrap(api.GET(`${complianceBase}/{companyId}/legal-reports`, { signal, params: { path: { companyId }, query: { year } } })),
    // Al cambiar de año, el reporte elegido no desaparece mientras llegan sus formatos.
    placeholderData: (previous) => previous,
  });

export interface ReportRequest {
  companyId: string;
  code: string;
  format: string;
  /** El año, en un reporte anual; si no, las dos fechas. */
  period: { year: number } | { from: string; to: string };
}

export function reportPath({ companyId, code, format, period }: ReportRequest): string {
  const query = new URLSearchParams('year' in period ? { year: String(period.year) } : period);
  if (format) query.set('format', format);
  return `${complianceBase}/${companyId}/legal-reports/${encodeURIComponent(code)}/file?${query.toString()}`;
}
