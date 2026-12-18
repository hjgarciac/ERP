import { useQueryClient } from '@tanstack/react-query';
import { api, idempotencyHeaders, unwrap } from '@/shared/api/client';
import type { components } from '@/shared/api/schema.gen';
import { useIdempotentMutation } from '@/shared/api/useIdempotentMutation';
import type { CursorPage, DataTableQuery } from '@/shared/ui/data-table/types';

type Schemas = components['schemas'];

export type SalesDocument = Schemas['SalesDocumentResponse'];
export type SalesSummary = Schemas['SalesDocumentSummary'];
export type SalesLine = Schemas['SalesLineResponse'];
export type SalesDraft = Schemas['SalesDocumentRequest'];
export type ProductHit = Schemas['ProductLookupResponse'];
export type Approval = Schemas['ApprovalResponse'];
export type PendingLine = Schemas['PendingLineResponse'];

/** Segmento de la ruta de cada tipo de documento. */
export type SalesKind = 'quotes' | 'orders' | 'invoices';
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
  priceOverride: 'sales.price.override',
  discountApprove: 'sales.discount.approve',
  creditApprove: 'sales.credit.approve',
} as const;

export const readPermission: Record<SalesKind, string> = {
  quotes: permissions.quoteRead,
  orders: permissions.orderRead,
  invoices: permissions.invoiceRead,
};

export const createPermission: Record<SalesKind, string> = {
  quotes: permissions.quoteCreate,
  orders: permissions.orderCreate,
  invoices: permissions.invoiceCreate,
};

export const salesKey = ['sales'] as const;
export const documentsKey = (kind: SalesKind) => [...salesKey, kind] as const;
export const approvalsKey = (kind: ApprovalKind) => [...salesKey, 'approvals', kind] as const;

const base = '/api/v1/sales';

// Los tres tipos comparten forma de petición y respuesta: se tipa con las rutas de facturas y se cambia el segmento.
const invoices = (kind: SalesKind) => `${base}/${kind}` as `${typeof base}/invoices`;
const invoice = (kind: SalesKind) => `${base}/${kind}/{id}` as `${typeof base}/invoices/{id}`;
const approvals = (kind: ApprovalKind) => `${base}/${kind}-approvals` as `${typeof base}/discount-approvals`;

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
    mutationFn: async ({ id, body, rowVersion, issue, issueKey, onSaved }: SaveDraftVariables, key: string) => {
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
          body: { rowVersion: saved.header.rowVersion },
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

/**
 * Si el borrador se puede editar en la pantalla de captura: sin emitir y sin líneas que vengan de otro documento (la factura
 * de un pedido, el pedido de una cotización). Esas líneas las fija el enlace y la Api no deja reemplazarlas.
 */
export const isEditableDraft = (document: SalesDocument) =>
  document.header.status === 'draft' && document.header.partyId !== null && !document.lines.some((l) => l.sourceLineId !== null);
