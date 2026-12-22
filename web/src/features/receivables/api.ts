import { useQueryClient } from '@tanstack/react-query';
import { fetchParties } from '@/features/parties/api';
import { api, idempotencyHeaders, unwrap } from '@/shared/api/client';
import type { components } from '@/shared/api/schema.gen';
import { useIdempotentMutation } from '@/shared/api/useIdempotentMutation';
import type { ChoiceSource, CursorPage, DataTableQuery } from '@/shared/ui/data-table/types';

type Schemas = components['schemas'];

export type OpenItem = Schemas['OpenItemResponse'];
export type OpenItemDetail = Schemas['OpenItemDetailResponse'];
export type Allocation = Schemas['AllocationResponse'];
export type AgingRow = Schemas['AgingResponse'];
export type PaymentSummary = Schemas['PaymentSummaryResponse'];
export type Payment = Schemas['PaymentResponse'];
export type PaymentDraft = Schemas['PaymentRequest'];
export type ApplicationInput = Schemas['ApplicationRequest'];
export type ExportLayout = Schemas['ExportLayoutResponse'];
export type ExportLayoutInput = Schemas['ExportLayoutRequest'];
export type RevaluationRun = Schemas['RevaluationRunResponse'];

/** Lo que se cobra a clientes o lo que se paga a proveedores: segmento de la ruta. */
export type Side = 'receivable' | 'payable';
/** Recibos de caja o comprobantes de egreso: segmento de la ruta. */
export type PaymentKind = 'receipts' | 'disbursements';

export const permissions = {
  receivableRead: 'receivables.receivable.read',
  payableRead: 'receivables.payable.read',
  receiptRead: 'receivables.receipt.read',
  receiptCreate: 'receivables.receipt.create',
  disbursementRead: 'receivables.disbursement.read',
  disbursementCreate: 'receivables.disbursement.create',
  applicationCreate: 'receivables.application.create',
  revaluationCreate: 'receivables.revaluation.create',
  accountingExport: 'receivables.accounting.export',
  accountingConfigure: 'receivables.accounting.configure',
} as const;

export const createPermission = { receipts: permissions.receiptCreate, disbursements: permissions.disbursementCreate } as const;
export const sideOf = { receipts: 'receivable', disbursements: 'payable' } as const;
export const kindOf = { receivable: 'receipts', payable: 'disbursements' } as const;
export const readPermission = { receivable: permissions.receivableRead, payable: permissions.payableRead } as const;

/** Medios de pago que entiende la Api. */
export const paymentMethods = ['cash', 'transfer', 'card', 'check', 'other'] as const;

export const receivablesKey = ['receivables'] as const;
export const itemsKey = (side: Side) => [...receivablesKey, side, 'items'] as const;
export const itemKey = (side: Side, id: string) => [...itemsKey(side), 'detail', id] as const;
export const agingKey = (side: Side) => [...receivablesKey, side, 'aging'] as const;
export const paymentsKey = (kind: PaymentKind) => [...receivablesKey, kind] as const;
export const layoutsKey = [...receivablesKey, 'layouts'] as const;

const base = '/api/v1/receivables';

// Los dos lados (y las dos clases de pago) comparten forma: se tipa con uno y se cambia el segmento.
const ofSide = <P extends string>(side: Side, path: P) => `${base}/${side}/${path}` as `${typeof base}/receivable/${P}`;
const payments = (kind: PaymentKind) => `${base}/${kind}` as `${typeof base}/receipts`;

/** Partidas de la sucursal, de la que vence primero a la última; con `balance: open`, solo las que tienen saldo. */
export const fetchItems = (
  side: Side,
  branchId: string | undefined,
  { cursor, limit, filters }: Pick<DataTableQuery, 'cursor' | 'limit' | 'filters'>,
  signal: AbortSignal,
): Promise<CursorPage<OpenItem>> =>
  unwrap(
    api.GET(ofSide(side, 'items'), {
      signal,
      params: {
        query: {
          Limit: limit,
          ...(cursor ? { Cursor: cursor } : {}),
          ...(branchId ? { branchId } : {}),
          ...(filters['party'] ? { partyId: filters['party'] } : {}),
          open: filters['balance'] === 'open',
        },
      },
    }),
  );

export const fetchItem = (side: Side, id: string, signal: AbortSignal): Promise<OpenItemDetail> =>
  unwrap(api.GET(ofSide(side, 'items/{id}'), { signal, params: { path: { id } } }));

/** Todo lo abierto de un tercero en la empresa (hasta 100 partidas): para aplicar un pago o un saldo a favor. */
export const fetchPartyItems = async (side: Side, companyId: string, partyId: string, signal: AbortSignal): Promise<CursorPage<OpenItem>> =>
  unwrap(api.GET(ofSide(side, 'items'), { signal, params: { query: { Limit: 100, companyId, partyId } } }));

export const fetchAging = (side: Side, companyId: string | undefined, asOf: string, signal: AbortSignal): Promise<AgingRow[]> =>
  unwrap(api.GET(ofSide(side, 'aging'), { signal, params: { query: { asOf, ...(companyId ? { companyId } : {}) } } }));

/** Aplica el saldo a favor de una partida a una o varias facturas del mismo tercero. */
export function useApplyCredit(side: Side) {
  const queryClient = useQueryClient();
  return useIdempotentMutation({
    meta: { suppressErrorToast: true },
    mutationFn: ({ id, applications }: { id: string; applications: ApplicationInput[] }, key: string) =>
      unwrap(api.POST(ofSide(side, 'items/{id}/apply'), { headers: idempotencyHeaders(key), params: { path: { id } }, body: { applications, date: null } })),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: receivablesKey }),
  });
}

/** Desaplica: la factura vuelve a deberse y el abono queda otra vez a favor. */
export function useReverseAllocation(side: Side) {
  const queryClient = useQueryClient();
  return useIdempotentMutation({
    meta: { suppressErrorToast: true },
    mutationFn: ({ id, reason }: { id: string; reason: string | null }, key: string) =>
      unwrap(api.POST(ofSide(side, 'allocations/{id}/reverse'), { headers: idempotencyHeaders(key), params: { path: { id } }, body: { reason, date: null } })),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: receivablesKey }),
  });
}

// ---------- Recibos de caja y comprobantes de egreso ----------

export const fetchPayments = (
  kind: PaymentKind,
  branchId: string | undefined,
  { cursor, limit, filters }: Pick<DataTableQuery, 'cursor' | 'limit' | 'filters'>,
  signal: AbortSignal,
): Promise<CursorPage<PaymentSummary>> =>
  unwrap(
    api.GET(payments(kind), {
      signal,
      params: {
        query: {
          Limit: limit,
          ...(cursor ? { Cursor: cursor } : {}),
          ...(branchId ? { branchId } : {}),
          ...(filters['party'] ? { partyId: filters['party'] } : {}),
          ...(filters['dateFrom'] ? { from: filters['dateFrom'] } : {}),
          ...(filters['dateTo'] ? { to: filters['dateTo'] } : {}),
        },
      },
    }),
  );

export const fetchPayment = (kind: PaymentKind, id: string, signal: AbortSignal): Promise<Payment> =>
  unwrap(api.GET(`${payments(kind)}/{id}` as `${typeof base}/receipts/{id}`, { signal, params: { path: { id } } }));

/** Registra el pago y lo aplica en la misma petición; lo que no se aplique queda a favor del tercero. */
export function useCreatePayment(kind: PaymentKind) {
  const queryClient = useQueryClient();
  return useIdempotentMutation({
    meta: { suppressErrorToast: true },
    mutationFn: (body: PaymentDraft, key: string): Promise<Payment> =>
      unwrap(api.POST(payments(kind), { headers: idempotencyHeaders(key), body })),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: receivablesKey }),
  });
}

// ---------- Terceros ----------

const partyLabel = (name: string, idNumber: string | null | undefined) => (idNumber ? `${name} · ${idNumber}` : name);

/** Clientes o proveedores, según el lado, para elegir y para filtrar. */
export const partyChoices: Record<Side, ChoiceSource> = {
  receivable: choicesOf('customer'),
  payable: choicesOf('supplier'),
};

function choicesOf(role: 'customer' | 'supplier'): ChoiceSource {
  return {
    // Bajo "parties": se refresca cuando cambia un tercero.
    queryKey: ['parties', 'receivables', role],
    fetchPage: async (query, signal) => {
      const found = await fetchParties({ ...query, filters: { ...query.filters, roles: role } }, signal);
      return { ...found, items: found.items.map((p) => ({ id: p.id, label: partyLabel(p.displayName, p.idNumber) })) };
    },
    labelOf: async (id, signal) => {
      const { party } = await unwrap(api.GET('/api/v1/parties/{partyId}', { signal, params: { path: { partyId: id } } }));
      return partyLabel(party.displayName, party.idNumber);
    },
  };
}

// ---------- Cierre: revaluación y exportación contable ----------

export function useRunRevaluation() {
  const queryClient = useQueryClient();
  return useIdempotentMutation({
    meta: { suppressErrorToast: true },
    mutationFn: (body: { companyId: string; asOf: string }, key: string): Promise<RevaluationRun> =>
      unwrap(api.POST(`${base}/revaluations`, { headers: idempotencyHeaders(key), body })),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: receivablesKey }),
  });
}

export const fetchLayouts = (signal: AbortSignal): Promise<ExportLayout[]> => unwrap(api.GET(`${base}/accounting/layouts`, { signal }));

export function useSaveLayout() {
  const queryClient = useQueryClient();
  return useIdempotentMutation({
    meta: { suppressErrorToast: true },
    mutationFn: ({ code, body }: { code: string; body: ExportLayoutInput }, key: string): Promise<ExportLayout> =>
      unwrap(api.PUT(`${base}/accounting/layouts/{code}`, { headers: idempotencyHeaders(key), params: { path: { code } }, body })),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: layoutsKey }),
  });
}

export interface ExportFilter {
  companyId: string;
  from: string;
  to: string;
  layout: string;
  allowUnmapped: boolean;
}

export function exportPath({ companyId, from, to, layout, allowUnmapped }: ExportFilter): string {
  const query = new URLSearchParams({ companyId, from, to });
  if (layout) query.set('layout', layout);
  if (allowUnmapped) query.set('allowUnmapped', 'true');
  return `${base}/accounting/export?${query.toString()}`;
}
