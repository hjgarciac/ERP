import { useQueryClient } from '@tanstack/react-query';
import { api, idempotencyHeaders, unwrap } from '@/shared/api/client';
import type { components } from '@/shared/api/schema.gen';
import { useIdempotentMutation } from '@/shared/api/useIdempotentMutation';
import type { CursorPage, DataTableQuery } from '@/shared/ui/data-table/types';

type Schemas = components['schemas'];

export type PurchaseSummary = Schemas['PurchaseDocumentSummary'];
export type PurchaseDocument = Schemas['PurchaseDocumentResponse'];
export type ReceivableLine = Schemas['SourcePendingResponse'];
export type ScannedLine = Schemas['ReceiptScanResponse'];
export type ReceiptLine = Schemas['PurchaseReceiptLineRequest'];
export type PurchaseDraft = Schemas['PurchaseDocumentRequest'];
export type PurchaseLineInput = Schemas['PurchaseLineRequest'];
export type PurchaseProduct = Schemas['PurchaseProductResponse'];
export type PurchaseApproval = Schemas['PurchaseApprovalResponse'];
export type InvoiceLineInput = Schemas['PurchaseInvoiceLineRequest'];

/** Segmento de la ruta de los documentos que se listan en pantalla. */
export type PurchaseKind = 'orders' | 'invoices' | 'receipts';
/** Los que se capturan con líneas libres: la orden y la compra directa (factura sin recepción). */
export type EntryKind = 'orders' | 'invoices';

export const permissions = {
  orderRead: 'purchasing.order.read',
  orderCreate: 'purchasing.order.create',
  orderApprove: 'purchasing.order.approve',
  receiptRead: 'purchasing.receipt.read',
  receiptCreate: 'purchasing.receipt.create',
  invoiceRead: 'purchasing.invoice.read',
  invoiceCreate: 'purchasing.invoice.create',
  certificateRead: 'purchasing.certificate.read',
  certificateCreate: 'purchasing.certificate.create',
  certificateVoid: 'purchasing.certificate.void',
} as const;

export const purchasingKey = ['purchasing'] as const;
export const pendingReceiptsKey = (branchId: string | undefined) => [...purchasingKey, 'pending-receipts', branchId ?? ''] as const;
export const receivableKey = (orderId: string) => [...purchasingKey, 'receivable', orderId] as const;
export const documentsKey = (kind: PurchaseKind) => [...purchasingKey, kind] as const;
export const approvalsKey = [...purchasingKey, 'approvals'] as const;

const base = '/api/v1/purchasing';

/** Órdenes emitidas de la sucursal con algo por recibir, con su avance. */
export const fetchPendingReceipts = (
  branchId: string | undefined,
  { cursor, limit }: Pick<DataTableQuery, 'cursor' | 'limit'>,
  signal: AbortSignal,
): Promise<CursorPage<PurchaseSummary>> =>
  unwrap(
    api.GET(`${base}/orders/pending-receipts`, {
      signal,
      params: { query: { Limit: limit, ...(cursor ? { Cursor: cursor } : {}), ...(branchId ? { branchId } : {}) } },
    }),
  );

/** Lo pendiente de cada línea de la orden, en la unidad de la línea. */
export const fetchReceivable = (orderId: string, signal: AbortSignal): Promise<ReceivableLine[]> =>
  unwrap(api.GET(`${base}/orders/{id}/receivable`, { signal, params: { path: { id: orderId } } }));

/** La línea de la orden que corresponde a un código escaneado (código de barras, del producto o de su empaque). */
export const scanOrderLine = (orderId: string, code: string, signal?: AbortSignal): Promise<ScannedLine> =>
  unwrap(api.GET(`${base}/orders/{id}/scan`, { ...(signal ? { signal } : {}), params: { path: { id: orderId }, query: { code } } }));

export interface ReceiveVariables {
  orderId: string;
  lines: ReceiptLine[];
}

/** Crea y emite la recepción: da entrada al inventario y recalcula el costo promedio. */
export function useReceiveOrder() {
  const queryClient = useQueryClient();
  return useIdempotentMutation({
    meta: { suppressErrorToast: true },
    mutationFn: ({ orderId, lines }: ReceiveVariables, key: string): Promise<PurchaseDocument> =>
      unwrap(api.POST(`${base}/receipts/from-order`, { headers: idempotencyHeaders(key), body: { orderId, lines, issue: true } })),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: purchasingKey }),
  });
}

// ---------- Órdenes, facturas y recepciones ----------

// Las tres listas comparten forma: se tipan con la de órdenes y se cambia el segmento.
const documents = (kind: PurchaseKind) => `${base}/${kind}` as `${typeof base}/orders`;
const document = (kind: PurchaseKind) => `${base}/${kind}/{id}` as `${typeof base}/orders/{id}`;

export const fetchPurchaseDocuments = (
  kind: PurchaseKind,
  branchId: string | undefined,
  { cursor, limit, filters }: Pick<DataTableQuery, 'cursor' | 'limit' | 'filters'>,
  signal: AbortSignal,
): Promise<CursorPage<PurchaseSummary>> =>
  unwrap(
    api.GET(documents(kind), {
      signal,
      params: {
        query: {
          Limit: limit,
          ...(cursor ? { Cursor: cursor } : {}),
          ...(branchId ? { branchId } : {}),
          ...(filters['status'] ? { status: filters['status'] } : {}),
          ...(filters['supplierId'] ? { supplierId: filters['supplierId'] } : {}),
        },
      },
    }),
  );

/** Productos que se compran: por código de barras exacto (con su unidad) o por SKU y nombre. */
export const lookupPurchaseProducts = (q: string, signal: AbortSignal): Promise<PurchaseProduct[]> =>
  unwrap(api.GET(`${base}/products/lookup`, { signal, params: { query: { q } } }));

/** Crea la orden o la compra directa; con `issue` la emite en la misma petición. */
export function useCreatePurchaseDocument(kind: EntryKind) {
  const queryClient = useQueryClient();
  return useIdempotentMutation({
    meta: { suppressErrorToast: true },
    mutationFn: (body: PurchaseDraft, key: string): Promise<PurchaseDocument> =>
      unwrap(api.POST(documents(kind), { headers: idempotencyHeaders(key), body })),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: purchasingKey }),
  });
}

/** Emite un borrador (por ejemplo, la orden ya aprobada). */
export function useIssuePurchaseDocument(kind: EntryKind) {
  const queryClient = useQueryClient();
  return useIdempotentMutation({
    meta: { suppressErrorToast: true },
    mutationFn: ({ id, rowVersion }: { id: string; rowVersion: number | string }, key: string): Promise<PurchaseDocument> =>
      unwrap(
        api.POST(`${document(kind)}/issue` as `${typeof base}/orders/{id}/issue`, {
          headers: idempotencyHeaders(key),
          params: { path: { id } },
          body: { rowVersion },
        }),
      ),
    onSettled: () => queryClient.invalidateQueries({ queryKey: purchasingKey }),
  });
}

/** Pide la aprobación de una orden en borrador; la decide otra persona. */
export function useRequestPurchaseApproval() {
  const queryClient = useQueryClient();
  return useIdempotentMutation({
    meta: { suppressErrorToast: true },
    mutationFn: ({ orderId, note }: { orderId: string; note: string | null }, key: string): Promise<PurchaseApproval> =>
      unwrap(api.POST(`${base}/orders/{id}/approvals`, { headers: idempotencyHeaders(key), params: { path: { id: orderId } }, body: { note } })),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: purchasingKey }),
  });
}

export const fetchPurchaseApprovals = (status: string, { cursor, limit }: Pick<DataTableQuery, 'cursor' | 'limit'>, signal: AbortSignal) =>
  unwrap(
    api.GET(`${base}/approvals`, {
      signal,
      params: { query: { Limit: limit, ...(cursor ? { Cursor: cursor } : {}), ...(status ? { status } : {}) } },
    }),
  ) as Promise<CursorPage<PurchaseApproval>>;

export function useDecidePurchaseApproval() {
  const queryClient = useQueryClient();
  return useIdempotentMutation({
    mutationFn: ({ id, approve, rowVersion }: { id: string; approve: boolean; rowVersion: number | string }, key: string): Promise<PurchaseApproval> =>
      unwrap(
        api.POST(`${base}/approvals/{id}/${approve ? 'approve' : 'reject'}` as `${typeof base}/approvals/{id}/approve`, {
          headers: idempotencyHeaders(key),
          params: { path: { id } },
          body: { note: null, rowVersion },
        }),
      ),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: purchasingKey }),
  });
}

/** Lo recibido sin facturar ni devolver de cada línea de la recepción, en la unidad de la línea. */
export const fetchInvoiceable = (receiptId: string, signal: AbortSignal): Promise<ReceivableLine[]> =>
  unwrap(api.GET(`${base}/receipts/{id}/invoiceable`, { signal, params: { path: { id: receiptId } } }));

export interface InvoiceReceiptsVariables {
  receiptIds: string[];
  supplierNumber: string;
  supplierDate: string | null;
  /** Solo donde se usa: así el resto no lo envía. */
  controlNumber?: string;
  lines: InvoiceLineInput[];
}

/** Factura del proveedor contra sus recepciones (conciliación de 3 vías al emitir). */
export function useInvoiceReceipts() {
  const queryClient = useQueryClient();
  return useIdempotentMutation({
    meta: { suppressErrorToast: true },
    mutationFn: (body: InvoiceReceiptsVariables, key: string): Promise<PurchaseDocument> =>
      unwrap(api.POST(`${base}/invoices/from-receipts`, { headers: idempotencyHeaders(key), body: { ...body, issue: true } })),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: purchasingKey }),
  });
}

export const documentKey = (kind: PurchaseKind, id: string) => [...documentsKey(kind), 'detail', id] as const;

/** Un documento con sus líneas, impuestos, aprobaciones y lo pendiente. */
export const fetchPurchaseDocument = (kind: PurchaseKind, id: string, signal: AbortSignal): Promise<PurchaseDocument> =>
  unwrap(api.GET(document(kind), { signal, params: { path: { id } } }));

/** Borrador de líneas propias: las que vienen de otro documento (recepción, solicitud) no se cambian, así que no se edita. */
export const isEditableDraft = (document: PurchaseDocument) =>
  document.header.status === 'draft' && document.lines.every((l) => l.sourceLineId === null);

export type ReplacePurchaseDraft = Schemas['ReplacePurchaseDocumentRequest'];

/** Reemplaza encabezado y líneas de un borrador; `rowVersion` evita pisar cambios de otra persona. */
export function useReplacePurchaseDocument(kind: EntryKind) {
  const queryClient = useQueryClient();
  return useIdempotentMutation({
    meta: { suppressErrorToast: true },
    mutationFn: ({ id, body }: { id: string; body: ReplacePurchaseDraft }, key: string): Promise<PurchaseDocument> =>
      unwrap(api.PUT(document(kind), { headers: idempotencyHeaders(key), params: { path: { id } }, body })),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: purchasingKey }),
  });
}

// ---------- Comprobantes de retención ----------

export type Certificate = Schemas['CertificateSummary'];
export type CertificateDetail = Schemas['CertificateResponse'];
export type PendingCertificate = Schemas['PendingCertificateResponse'];
export type CertificateOptions = Schemas['WithholdingCertificateOptions'];
export type CertificateDraft = Schemas['IssueCertificateRequest'];

const certificates = `${base}/withholding-certificates` as const;

export const certificatesKey = [...purchasingKey, 'certificates'] as const;
export const certificatePdfPath = (id: string) => `${certificates}/${id}/pdf`;

/** Las retenciones que cada empresa documenta con comprobante; vacío donde el país no los usa. */
export const fetchCertificateOptions = (signal: AbortSignal): Promise<CertificateOptions> => unwrap(api.GET(`${certificates}/options`, { signal }));

export const fetchCertificates = (
  branchId: string | undefined,
  { cursor, limit, filters }: Pick<DataTableQuery, 'cursor' | 'limit' | 'filters'>,
  signal: AbortSignal,
): Promise<CursorPage<Certificate>> =>
  unwrap(
    api.GET(certificates, {
      signal,
      params: {
        query: {
          Limit: limit,
          ...(cursor ? { Cursor: cursor } : {}),
          ...(branchId ? { branchId } : {}),
          ...(filters['status'] ? { status: filters['status'] } : {}),
          ...(filters['supplier'] ? { supplierId: filters['supplier'] } : {}),
          ...(filters['tax'] ? { taxCode: filters['tax'] } : {}),
          ...(filters['dateFrom'] ? { from: filters['dateFrom'] } : {}),
          ...(filters['dateTo'] ? { to: filters['dateTo'] } : {}),
        },
      },
    }),
  );

export const fetchCertificate = (id: string, signal: AbortSignal): Promise<CertificateDetail> =>
  unwrap(api.GET(`${certificates}/{id}`, { signal, params: { path: { id } } }));

/** Documentos del proveedor con esa retención que no están en un comprobante vigente (hasta 100). */
export const fetchPendingCertificates = (
  branchId: string,
  supplierId: string,
  taxCode: string,
  signal: AbortSignal,
): Promise<CursorPage<PendingCertificate>> =>
  unwrap(api.GET(`${certificates}/pending`, { signal, params: { query: { Limit: 100, branchId, supplierId, taxCode } } }));

export function useIssueCertificate() {
  const queryClient = useQueryClient();
  return useIdempotentMutation({
    meta: { suppressErrorToast: true },
    mutationFn: (body: CertificateDraft, key: string): Promise<CertificateDetail> =>
      unwrap(api.POST(certificates, { headers: idempotencyHeaders(key), body })),
    onSettled: () => queryClient.invalidateQueries({ queryKey: certificatesKey }),
  });
}

export function useVoidCertificate() {
  const queryClient = useQueryClient();
  return useIdempotentMutation({
    meta: { suppressErrorToast: true },
    mutationFn: ({ id, reason, rowVersion }: { id: string; reason: string; rowVersion: number | string }, key: string): Promise<CertificateDetail> =>
      unwrap(api.POST(`${certificates}/{id}/void`, { headers: idempotencyHeaders(key), params: { path: { id } }, body: { reason, rowVersion } })),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: certificatesKey }),
  });
}
