import { useQueryClient } from '@tanstack/react-query';
import type { SalePayment } from './collection';
import { api, idempotencyHeaders, unwrap } from '@/shared/api/client';
import type { components } from '@/shared/api/schema.gen';
import { useIdempotentMutation } from '@/shared/api/useIdempotentMutation';
import type { ChoiceSource, CursorPage, DataTableQuery } from '@/shared/ui/data-table/types';
import { fetchParties } from '@/features/parties/api';

type Schemas = components['schemas'];

export type SalesDocument = Schemas['SalesDocumentResponse'];
export type SalesSummary = Schemas['SalesDocumentSummary'];
export type SalesLine = Schemas['SalesLineResponse'];
export type SalesDraft = Schemas['SalesDocumentRequest'];
export type ProductHit = Schemas['ProductLookupResponse'];
export type Approval = Schemas['ApprovalResponse'];
export type CommissionRate = Schemas['CommissionRateResponse'];
export type PendingLine = Schemas['PendingLineResponse'];
export type LinkedLine = Schemas['LinkedLineResponse'];
export type CreditNoteLine = Schemas['CreditNoteLineRequest'];
export type DebitNoteLine = Schemas['DebitNoteLineRequest'];
export type ReturnLine = Schemas['ReturnLineRequest'];

/** Segmento de la ruta de cada tipo de documento. */
export type SalesKind = EntryKind | CorrectionKind;
/** Documentos que se capturan con líneas libres en la pantalla de venta. */
export type EntryKind = 'quotes' | 'orders' | 'invoices' | 'pos-tickets';

/** Documentos que corrigen una factura: se crean desde ella (o desde la nota crédito), no con líneas libres. */
export type CorrectionKind = 'credit-notes' | 'debit-notes' | 'returns';
/** Lo que pasa con la mercancía de cada línea de una nota crédito. */
export type Disposition = 'restock' | 'quarantine' | 'scrap' | 'none';
export const dispositions: Disposition[] = ['restock', 'quarantine', 'scrap', 'none'];
export type ApprovalKind = 'discount' | 'credit';
export type PaymentKind = 'cash' | 'credit' | 'installments';

export const permissions = {
  quoteRead: 'sales.quote.read',
  quoteCreate: 'sales.quote.create',
  orderRead: 'sales.order.read',
  orderCreate: 'sales.order.create',
  orderCancel: 'sales.order.cancel',
  invoiceRead: 'sales.invoice.read',
  invoiceCreate: 'sales.invoice.create',
  invoiceVoid: 'sales.invoice.void',
  posTicketRead: 'sales.pos_ticket.read',
  posTicketCreate: 'sales.pos_ticket.create',
  posTicketVoid: 'sales.pos_ticket.void',
  creditNoteRead: 'sales.credit_note.read',
  creditNoteCreate: 'sales.credit_note.create',
  creditNoteVoid: 'sales.credit_note.void',
  debitNoteRead: 'sales.debit_note.read',
  debitNoteCreate: 'sales.debit_note.create',
  debitNoteVoid: 'sales.debit_note.void',
  returnRead: 'sales.return.read',
  returnCreate: 'sales.return.create',
  priceOverride: 'sales.price.override',
  discountApprove: 'sales.discount.approve',
  creditApprove: 'sales.credit.approve',
  commissionRead: 'sales.commission.read',
  commissionManage: 'sales.commission.manage',
} as const;

export const readPermission: Record<SalesKind, string> = {
  quotes: permissions.quoteRead,
  orders: permissions.orderRead,
  invoices: permissions.invoiceRead,
  'pos-tickets': permissions.posTicketRead,
  'credit-notes': permissions.creditNoteRead,
  'debit-notes': permissions.debitNoteRead,
  returns: permissions.returnRead,
};

export const createPermission: Record<SalesKind, string> = {
  quotes: permissions.quoteCreate,
  orders: permissions.orderCreate,
  invoices: permissions.invoiceCreate,
  'pos-tickets': permissions.posTicketCreate,
  'credit-notes': permissions.creditNoteCreate,
  'debit-notes': permissions.debitNoteCreate,
  returns: permissions.returnCreate,
};

/** Quién anula cada tipo emitido; las cotizaciones, los pedidos (se cancelan) y las devoluciones no se anulan. */
export const voidPermission: Partial<Record<SalesKind, string>> = {
  invoices: permissions.invoiceVoid,
  'pos-tickets': permissions.posTicketVoid,
  'credit-notes': permissions.creditNoteVoid,
  'debit-notes': permissions.debitNoteVoid,
};

export const salesKey = ['sales'] as const;
export const documentsKey = (kind: SalesKind) => [...salesKey, kind] as const;
export const commissionRatesKey = [...salesKey, 'commission-rates'] as const;
export const approvalsKey = (kind: ApprovalKind) => [...salesKey, 'approvals', kind] as const;

const base = '/api/v1/sales';

// Los tres tipos comparten forma de petición y respuesta: se tipa con las rutas de facturas y se cambia el segmento.
const invoices = (kind: SalesKind) => `${base}/${kind}` as `${typeof base}/invoices`;
const invoice = (kind: SalesKind) => `${base}/${kind}/{id}` as `${typeof base}/invoices/{id}`;
const approvals = (kind: ApprovalKind) => `${base}/${kind}-approvals` as `${typeof base}/discount-approvals`;

/** Cómo se muestra un cliente en una lista o un filtro: nombre e identificación. */
export const customerLabel = (name: string, idNumber: string | null | undefined) => (idNumber ? `${name} · ${idNumber}` : name);

/** Clientes para filtrar las listas: también los inactivos, porque sus documentos siguen ahí. */
export const customerChoices: ChoiceSource = {
  // Bajo "parties": se refresca cuando cambia un tercero.
  queryKey: ['parties', 'sales-customers'],
  fetchPage: async (query, signal) => {
    const found = await fetchParties({ ...query, filters: { ...query.filters, roles: 'customer' } }, signal);
    return { ...found, items: found.items.map((p) => ({ id: p.id, label: customerLabel(p.displayName, p.idNumber) })) };
  },
  labelOf: async (id, signal) => {
    const { party } = await unwrap(api.GET('/api/v1/parties/{partyId}', { signal, params: { path: { partyId: id } } }));
    return customerLabel(party.displayName, party.idNumber);
  },
};

/** Filtros de las listas de ventas que se guardan en la dirección de la página. */
export type SalesListSearch = Partial<Record<'number' | 'status' | 'dateFrom' | 'dateTo' | 'customer', string>>;

const isoDay = /^\d{4}-\d{2}-\d{2}$/;
const uuid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

/** Lo que llega en la dirección, sin lo que no es un filtro válido (una fecha mal escrita se descarta). */
export function toSalesListSearch(search: Record<string, unknown>): SalesListSearch {
  const text = (key: string) => (typeof search[key] === 'string' && search[key].trim() !== '' ? search[key].trim() : undefined);
  const day = (key: string) => (isoDay.test(text(key) ?? '') ? text(key) : undefined);
  const customer = text('customer');
  const found = {
    number: text('number'),
    status: text('status'),
    dateFrom: day('dateFrom'),
    dateTo: day('dateTo'),
    customer: customer && uuid.test(customer) ? customer : undefined,
  };
  return Object.fromEntries(Object.entries(found).filter(([, v]) => v !== undefined));
}

export const fetchSalesDocuments = (
  kind: SalesKind,
  branchId: string | undefined,
  { cursor, limit, filters }: DataTableQuery,
  signal: AbortSignal,
): Promise<CursorPage<SalesSummary>> =>
  unwrap(
    api.GET(invoices(kind), {
      signal,
      params: {
        query: {
          Limit: limit,
          ...(cursor ? { Cursor: cursor } : {}),
          ...(branchId ? { branchId } : {}),
          ...(filters['status'] ? { status: filters['status'] } : {}),
          ...(filters['number'] ? { number: filters['number'] } : {}),
          ...(filters['dateFrom'] ? { from: filters['dateFrom'] } : {}),
          ...(filters['dateTo'] ? { to: filters['dateTo'] } : {}),
          ...(filters['customer'] ? { partyId: filters['customer'] } : {}),
        },
      },
    }),
  );

export const fetchSalesDocument = (kind: SalesKind, id: string, signal: AbortSignal): Promise<SalesDocument> =>
  unwrap(api.GET(invoice(kind), { signal, params: { path: { id } } }));

/** Totales del borrador sin guardarlo: para la pantalla en vivo. */
export const calculateDraft = (kind: SalesKind, body: SalesDraft, signal: AbortSignal): Promise<SalesDocument> =>
  unwrap(api.POST(`${invoices(kind)}/calculate` as `${typeof base}/invoices/calculate`, { signal, body }));

export const lookupProducts = (
  query: { q: string; branchId: string; partyId?: string; warehouseId?: string },
  signal: AbortSignal,
): Promise<ProductHit[]> =>
  unwrap(api.GET(`${base}/products/lookup`, { signal, params: { query } }));

export const fetchApprovals = (kind: ApprovalKind, status: string, { cursor, limit }: DataTableQuery, signal: AbortSignal) =>
  unwrap(
    api.GET(approvals(kind), {
      signal,
      params: { query: { Limit: limit, ...(cursor ? { Cursor: cursor } : {}), ...(status ? { status } : {}) } },
    }),
  ) as Promise<CursorPage<Approval>>;

function useInvalidateSales() {
  const queryClient = useQueryClient();
  return () => queryClient.invalidateQueries({ queryKey: salesKey });
}

export function useCreateSalesDocument(kind: SalesKind) {
  const invalidate = useInvalidateSales();
  return useIdempotentMutation({
    // Las pantallas de ventas muestran el error donde ocurrió: sin aviso flotante repetido.
    meta: { suppressErrorToast: true },
    mutationFn: (body: SalesDraft, key: string) => unwrap(api.POST(invoices(kind), { headers: idempotencyHeaders(key), body })),
    onSuccess: invalidate,
  });
}

export interface SaveDraftVariables {
  id: string;
  body: SalesDraft;
  rowVersion: number | string;
  issue: boolean;
  /** Con qué paga el cliente, si al emitir también se cobra. */
  payments: SalePayment[] | null;
  /** La emisión es otra escritura: lleva su propia llave, fija para los reintentos de este guardado. */
  issueKey: string;
  /** Al guardar, antes de emitir: si la emisión falla, la pantalla ya tiene la versión nueva para reintentar. */
  onSaved?: (saved: SalesDocument) => void;
}

/**
 * Guarda los cambios de un borrador (reemplaza encabezado y líneas, con control de versión) y, si se pide, lo emite después.
 * Si la emisión falla, los cambios ya quedaron guardados.
 */
export function useSaveSalesDraft(kind: SalesKind) {
  const invalidate = useInvalidateSales();
  return useIdempotentMutation({
    // Las pantallas de ventas muestran el error donde ocurrió: sin aviso flotante repetido.
    meta: { suppressErrorToast: true },
    mutationFn: async ({ id, body, rowVersion, issue, payments, issueKey, onSaved }: SaveDraftVariables, key: string) => {
      const { issue: _ignored, ...draft } = body;
      const saved = await unwrap(
        api.PUT(invoice(kind), { headers: idempotencyHeaders(key), params: { path: { id } }, body: { ...draft, rowVersion } }),
      );
      onSaved?.(saved);
      if (!issue) return saved;
      return unwrap(
        api.POST(`${invoice(kind)}/issue` as `${typeof base}/invoices/{id}/issue`, {
          headers: idempotencyHeaders(issueKey),
          params: { path: { id } },
          body: { rowVersion: saved.header.rowVersion, ...(payments ? { payments } : {}) },
        }),
      );
    },
    onSettled: invalidate,
  });
}

export function useIssueSalesDocument(kind: SalesKind) {
  const invalidate = useInvalidateSales();
  return useIdempotentMutation({
    // Las pantallas de ventas muestran el error donde ocurrió: sin aviso flotante repetido.
    meta: { suppressErrorToast: true },
    mutationFn: ({ id, rowVersion }: { id: string; rowVersion: number | string }, key: string) =>
      unwrap(
        api.POST(`${invoice(kind)}/issue` as `${typeof base}/invoices/{id}/issue`, {
          headers: idempotencyHeaders(key),
          params: { path: { id } },
          body: { rowVersion },
        }),
      ),
    onSuccess: invalidate,
  });
}

export function useConvertQuote() {
  const invalidate = useInvalidateSales();
  return useIdempotentMutation({
    // Las pantallas de ventas muestran el error donde ocurrió: sin aviso flotante repetido.
    meta: { suppressErrorToast: true },
    mutationFn: ({ quoteId }: { quoteId: string }, key: string) =>
      unwrap(api.POST(`${base}/orders/from-quote`, { headers: idempotencyHeaders(key), body: { quoteId, issue: true } })),
    onSuccess: invalidate,
  });
}

/** Factura todo lo pendiente del pedido. */
export function useInvoiceOrder() {
  const invalidate = useInvalidateSales();
  return useIdempotentMutation({
    // Las pantallas de ventas muestran el error donde ocurrió: sin aviso flotante repetido.
    meta: { suppressErrorToast: true },
    mutationFn: ({ orderId }: { orderId: string }, key: string) =>
      unwrap(api.POST(`${base}/invoices/from-order`, { headers: idempotencyHeaders(key), body: { orderId, lines: null, issue: true } })),
    onSuccess: invalidate,
  });
}

export function useCancelOrder() {
  const invalidate = useInvalidateSales();
  return useIdempotentMutation({
    // Las pantallas de ventas muestran el error donde ocurrió: sin aviso flotante repetido.
    meta: { suppressErrorToast: true },
    mutationFn: ({ id, reason, rowVersion }: { id: string; reason: string; rowVersion: number | string }, key: string) =>
      unwrap(
        api.POST(`${base}/orders/{id}/cancel`, { headers: idempotencyHeaders(key), params: { path: { id } }, body: { reason, rowVersion } }),
      ),
    onSuccess: invalidate,
  });
}

export function useRequestApproval(kind: SalesKind) {
  const invalidate = useInvalidateSales();
  return useIdempotentMutation({
    // Las pantallas de ventas muestran el error donde ocurrió: sin aviso flotante repetido.
    meta: { suppressErrorToast: true },
    mutationFn: ({ documentId, approval }: { documentId: string; approval: ApprovalKind }, key: string) =>
      unwrap(
        api.POST(`${invoice(kind)}/approvals` as `${typeof base}/invoices/{id}/approvals`, {
          headers: idempotencyHeaders(key),
          params: { path: { id: documentId } },
          body: { kind: approval, note: null },
        }),
      ),
    onSuccess: invalidate,
  });
}

const commissionRates = `${base}/companies/{companyId}/commission-rates` as const;

/** Porcentajes de comisión de una empresa, del más nuevo al más viejo; con `endsFrom`, solo los que siguen o empezarán a regir. */
export const fetchCommissionRates = (
  companyId: string,
  filter: { salespersonId?: string; endsFrom?: string },
  { cursor, limit }: DataTableQuery,
  signal: AbortSignal,
): Promise<CursorPage<CommissionRate>> =>
  unwrap(
    api.GET(commissionRates, { signal, params: { path: { companyId }, query: { ...filter, Limit: limit, ...(cursor ? { Cursor: cursor } : {}) } } }),
  );

export function useRegisterCommissionRate(companyId: string) {
  const invalidate = useInvalidateSales();
  return useIdempotentMutation({
    meta: { suppressErrorToast: true },
    mutationFn: (body: Schemas['RegisterCommissionRateRequest'], key: string) =>
      unwrap(api.POST(commissionRates, { headers: idempotencyHeaders(key), params: { path: { companyId } }, body })),
    onSuccess: invalidate,
  });
}

/** Cambia solo el último día: el porcentaje y su inicio quedan como se registraron. */
export function useEndCommissionRate(companyId: string) {
  const invalidate = useInvalidateSales();
  return useIdempotentMutation({
    meta: { suppressErrorToast: true },
    mutationFn: ({ id, ...body }: { id: string } & Schemas['EndCommissionRateRequest'], key: string) =>
      unwrap(api.PUT(`${commissionRates}/{rateId}`, { headers: idempotencyHeaders(key), params: { path: { companyId, rateId: id } }, body })),
    onSuccess: invalidate,
  });
}

/** Se confirma en un diálogo que ya se cerró: el error sale como aviso. */
export function useVoidCommissionRate(companyId: string) {
  const invalidate = useInvalidateSales();
  return useIdempotentMutation({
    mutationFn: ({ id }: { id: string }, key: string) =>
      unwrap(api.DELETE(`${commissionRates}/{rateId}`, { headers: idempotencyHeaders(key), params: { path: { companyId, rateId: id } } })),
    onSettled: invalidate,
  });
}

export function useDecideApproval(kind: ApprovalKind) {
  const invalidate = useInvalidateSales();
  return useIdempotentMutation({
    // Las pantallas de ventas muestran el error donde ocurrió: sin aviso flotante repetido.
    meta: { suppressErrorToast: true },
    mutationFn: ({ id, approve, rowVersion }: { id: string; approve: boolean; rowVersion: number | string }, key: string) =>
      unwrap(
        api.POST(`${approvals(kind)}/{id}/${approve ? 'approve' : 'reject'}` as `${typeof base}/discount-approvals/{id}/approve`, {
          headers: idempotencyHeaders(key),
          params: { path: { id } },
          body: { note: null, rowVersion },
        }),
      ),
    onSuccess: invalidate,
  });
}

// ---------- Notas, devoluciones y anulación ----------

/** Lo que aún se puede devolver de cada línea de una factura, en unidad base. */
export const fetchReturnable = (invoiceId: string, signal: AbortSignal): Promise<LinkedLine[]> =>
  unwrap(api.GET(`${base}/invoices/{id}/returnable`, { signal, params: { path: { id: invoiceId } } }));

/** Lo que aún falta recibir en el almacén de cada línea de una nota crédito, en unidad base. */
export const fetchReceivable = (creditNoteId: string, signal: AbortSignal): Promise<LinkedLine[]> =>
  unwrap(api.GET(`${base}/credit-notes/{id}/receivable`, { signal, params: { path: { id: creditNoteId } } }));

export interface CreditNoteVariables {
  invoiceId: string;
  reason: string;
  lines: CreditNoteLine[];
}

/** Nota crédito emitida sobre las líneas indicadas de la factura. */
export function useCreateCreditNote() {
  const invalidate = useInvalidateSales();
  return useIdempotentMutation({
    meta: { suppressErrorToast: true },
    mutationFn: ({ invoiceId, reason, lines }: CreditNoteVariables, key: string) =>
      unwrap(api.POST(`${base}/credit-notes/from-invoice`, { headers: idempotencyHeaders(key), body: { invoiceId, reason, lines, issue: true } })),
    onSuccess: invalidate,
  });
}

export interface DebitNoteVariables {
  invoiceId: string;
  reason: string;
  lines: DebitNoteLine[];
}

/** Nota débito emitida: ajustes de precio de líneas de la factura u otros cargos. */
export function useCreateDebitNote() {
  const invalidate = useInvalidateSales();
  return useIdempotentMutation({
    meta: { suppressErrorToast: true },
    mutationFn: ({ invoiceId, reason, lines }: DebitNoteVariables, key: string) =>
      unwrap(api.POST(`${base}/debit-notes/from-invoice`, { headers: idempotencyHeaders(key), body: { invoiceId, reason, lines, issue: true } })),
    onSuccess: invalidate,
  });
}

/** Recibe en el almacén lo devuelto contra una nota crédito (reingresa al costo con que salió). */
export function useCreateReturn() {
  const invalidate = useInvalidateSales();
  return useIdempotentMutation({
    meta: { suppressErrorToast: true },
    mutationFn: ({ creditNoteId, lines }: { creditNoteId: string; lines: ReturnLine[] }, key: string) =>
      unwrap(api.POST(`${base}/returns/from-credit-note`, { headers: idempotencyHeaders(key), body: { creditNoteId, lines, issue: true } })),
    onSuccess: invalidate,
  });
}

/** Anula con motivo una factura o nota emitida; la Api dice si el estado fiscal, los pagos o las notas lo impiden. */
export function useVoidSalesDocument(kind: SalesKind) {
  const invalidate = useInvalidateSales();
  return useIdempotentMutation({
    meta: { suppressErrorToast: true },
    mutationFn: ({ id, reason, rowVersion }: { id: string; reason: string; rowVersion: number | string }, key: string) =>
      unwrap(
        api.POST(`${invoice(kind)}/void` as `${typeof base}/invoices/{id}/void`, {
          headers: idempotencyHeaders(key),
          params: { path: { id } },
          body: { reason, rowVersion },
        }),
      ),
    onSuccess: invalidate,
  });
}

/**
 * Si el borrador se puede editar en la pantalla de captura: sin emitir y sin líneas que vengan de otro documento (la factura
 * de un pedido, el pedido de una cotización). Esas líneas las fija el enlace y la Api no deja reemplazarlas.
 */
export const isEditableDraft = (document: SalesDocument) =>
  document.header.status === 'draft' && document.header.partyId !== null && !document.lines.some((l) => l.sourceLineId !== null);

/** Cómo se ve un cliente en el selector de los documentos: nombre e identificación. */
export const customerChoice = (party: { id: string; displayName: string; idNumber: string }) => ({
  id: party.id,
  label: `${party.displayName} · ${party.idNumber}`,
});
