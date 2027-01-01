import { X } from 'lucide-react';
import { useMemo, useRef, useState, type KeyboardEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { useQuery } from '@tanstack/react-query';
import { Link, useNavigate, useParams } from '@tanstack/react-router';
import {
  fetchPurchaseDocument,
  isEditableDraft,
  lookupPurchaseProducts,
  purchasingKey,
  useCreatePurchaseDocument,
  useIssuePurchaseDocument,
  useReplacePurchaseDocument,
  useRequestPurchaseApproval,
  type EntryKind,
  type PurchaseDocument,
  type PurchaseLineInput,
  type PurchaseProduct,
} from './api';
import { fetchParties } from '@/features/parties/api';
import { useWarehouses } from '@/features/inventory/api';
import { ApiError } from '@/shared/api/problem';
import { useFormat } from '@/shared/i18n/useFormat';
import { useActiveOrg } from '@/shared/layout/org';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { Button } from '@/shared/ui/button';
import type { DataTableQuery } from '@/shared/ui/data-table/types';
import { ErrorState } from '@/shared/ui/ErrorState';
import { Field } from '@/shared/ui/field';
import { Input, NativeSelect } from '@/shared/ui/input';
import { useDebouncedValue } from '@/shared/ui/data-table/useDebouncedValue';
import { Card, PageHeader, Spinner } from '@/shared/ui/misc';
import { SearchSelect, type Choice } from '@/shared/ui/search-select';
import { toast } from '@/shared/ui/toast-store';

interface DraftLine {
  key: string;
  product: PurchaseProduct;
  quantity: string;
  unitPrice: string;
  discountPercent: string;
  lotNumber: string;
  expiresOn: string;
  serials: string;
  /** Solo si la línea guardada entra a un almacén distinto del que muestra el encabezado. */
  warehouseId: string | null;
}

const toNumber = (value: string) => (value.trim() === '' ? NaN : Number(value.replace(',', '.')));
const decimal = (value: string) => value.trim().replace(',', '.');
const serialsOf = (text: string) => text.split(/[\s,;]+/).filter((s) => s !== '');

const fetchSuppliers = async (query: DataTableQuery, signal: AbortSignal) => {
  const found = await fetchParties({ ...query, filters: { ...query.filters, roles: 'supplier', status: 'active' } }, signal);
  return { ...found, items: found.items.map((p): Choice => ({ id: p.id, label: p.idNumber ? `${p.displayName} · ${p.idNumber}` : p.displayName })) };
};

/** Desde cuántos caracteres se busca mientras se escribe. */
const MIN_SEARCH = 2;

const listOf = { orders: '/purchasing/orders', invoices: '/purchasing/invoices' } as const;
const editRouteOf = { orders: '/app/purchasing/orders/$id/edit', invoices: '/app/purchasing/invoices/$id/edit' } as const;

/** Orden de compra nueva: al emitirla puede pedir aprobación según las reglas de la empresa. */
export const NewOrderPage = () => <PurchaseEntryPage kind="orders" />;

/** El código de error que deja la orden en borrador a la espera de su aprobación. */
const approvalRequired = 'purchasing.order.approval_required';

/** El almacén del encabezado de un borrador: el de su primera línea con existencias (los servicios no llevan). */
const warehouseOf = (document: PurchaseDocument) => document.lines.find((l) => l.warehouseId)?.warehouseId ?? '';

/**
 * Línea de captura a partir de una línea guardada: el producto se muestra con la descripción que quedó en el documento. Lo que
 * lleva almacén es inventariable, y como el borrador no se guarda sin el lote, el vencimiento o las series que el producto
 * exige, lo que trae la línea dice qué controla.
 */
const draftLineOf = (line: PurchaseDocument['lines'][number], warehouseId: string): DraftLine => ({
  key: line.id,
  product: {
    // Una variante se guarda con su padre en productId, pero se compra la variante.
    productId: line.variantId ?? line.productId ?? '', sku: '', name: line.description, type: line.warehouseId ? 'stockable' : 'service',
    unit: line.unit, baseUnit: line.unit, tracksLots: line.lotNumber !== null, tracksExpiry: line.expiresOn !== null,
    tracksSerials: line.serials.length > 0, byBarcode: false,
  },
  quantity: String(Number(line.quantity)),
  unitPrice: String(Number(line.unitPrice)),
  discountPercent: String(Number(line.discountPercent)),
  lotNumber: line.lotNumber ?? '',
  expiresOn: line.expiresOn ?? '',
  serials: line.serials.join(' '),
  warehouseId: line.warehouseId && line.warehouseId !== warehouseId ? line.warehouseId : null,
});

/** Orden en borrador, en la misma pantalla de captura. */
export const EditOrderPage = () => <EditDraftPage kind="orders" />;
/** Factura de proveedor en borrador, en la misma pantalla de captura. */
export const EditInvoicePage = () => <EditDraftPage kind="invoices" />;

/** Carga el borrador; emitido, o con líneas que vienen de otro documento, no se edita. */
function EditDraftPage({ kind }: { kind: EntryKind }) {
  const { t } = useTranslation('purchasing');
  const { id } = useParams({ from: editRouteOf[kind] });
  const found = useQuery({
    // Fuera de las claves de compras: guardar las invalida y recargar el borrador mientras se edita lo cambiaría bajo la pantalla.
    queryKey: ['purchasing-draft-edit', kind, id],
    queryFn: ({ signal }) => fetchPurchaseDocument(kind, id, signal),
    staleTime: Infinity,
    refetchOnWindowFocus: false,
    // Siempre la versión vigente al abrir: editar sobre una copia vieja chocaría al guardar.
    gcTime: 0,
  });
  usePageTitle(t(`entry.${kind}.editTitle`));
  if (found.isPending) return <Spinner label={t('common:table.loading')} />;
  if (found.isError) return <ErrorState error={found.error} onRetry={() => void found.refetch()} />;
  if (!isEditableDraft(found.data)) {
    return (
      <div className="space-y-3">
        <PageHeader title={t(`entry.${kind}.editTitle`)} />
        <p role="status" className="text-sm text-muted-foreground">
          {t(found.data.header.status === 'draft' ? 'entry.linked' : `entry.${kind}.notEditable`)}
        </p>
        <Button variant="outline" asChild>
          <Link to={listOf[kind]}>{t(`entry.${kind}.backToList`)}</Link>
        </Button>
      </div>
    );
  }
  return <PurchaseEntryPage key={found.data.header.id} kind={kind} existing={found.data} />;
}

/** Compra directa: la factura del proveedor sin orden ni recepción; lo inventariable entra al inventario al emitirla. */
export const DirectPurchasePage = () => <PurchaseEntryPage kind="invoices" />;

function PurchaseEntryPage({ kind, existing }: { kind: EntryKind; existing?: PurchaseDocument }) {
  const { t } = useTranslation('purchasing');
  const text = (key: string, options?: Record<string, unknown>) => t(`entry.${kind}.${key}`, options ?? {});
  const title = existing ? text('editTitle') : text('title');
  usePageTitle(title);
  const org = useActiveOrg();
  // El borrador conserva su sucursal aunque se haya cambiado la activa.
  const branchId = existing?.header.branchId ?? org?.branch?.id ?? null;
  const branchName = existing ? null : (org?.branch?.name ?? null);
  const navigate = useNavigate();
  const format = useFormat();
  const warehouses = useWarehouses().filter((w) => w.branchId === branchId && w.isActive && w.type !== 'transit');

  const [supplier, setSupplier] = useState<Choice | null>(() =>
    existing?.header.supplierId ? { id: existing.header.supplierId, label: existing.header.supplierName ?? existing.header.supplierId } : null,
  );
  const [warehouseChoice, setWarehouseId] = useState<string>(existing ? warehouseOf(existing) : '');
  const warehouseId = warehouseChoice || warehouses[0]?.id || '';
  const [supplierNumber, setSupplierNumber] = useState(existing?.supplierNumber ?? '');
  const [supplierDate, setSupplierDate] = useState(existing?.supplierDate ?? '');
  const [controlNumber, setControlNumber] = useState(existing?.controlNumber ?? '');
  const [notes, setNotes] = useState(existing?.notes ?? '');
  const [lines, setLines] = useState<DraftLine[]>(() => existing?.lines.map((l) => draftLineOf(l, warehouseOf(existing))) ?? []);
  // Cambia con cada guardado: si después falla la emisión, volver a guardar parte de la versión que quedó.
  const [rowVersion, setRowVersion] = useState(existing?.header.rowVersion ?? null);
  const create = useCreatePurchaseDocument(kind);
  const replace = useReplacePurchaseDocument(kind);
  const issueDraft = useIssuePurchaseDocument(kind);
  const saving = create.isPending || replace.isPending || issueDraft.isPending;
  const saveError = create.error ?? replace.error ?? issueDraft.error;
  const requestApproval = useRequestPurchaseApproval();
  const [approvalDraft, setApprovalDraft] = useState<string | null>(null);
  const isInvoice = kind === 'invoices';
  // Solo donde el país lo usa, o si el borrador ya lo trae: reemplazarlo sin él lo borraría.
  const usesControl = isInvoice && (Boolean(org?.company.usesCertificates) || Boolean(existing?.controlNumber));

  const add = (product: PurchaseProduct) =>
    setLines((current) => {
      // Leer otra vez el mismo producto en la misma unidad suma uno.
      const same = current.find((l) => l.product.productId === product.productId && l.product.unit === product.unit);
      if (same) {
        return current.map((l) => (l === same ? { ...l, quantity: String((toNumber(l.quantity) || 0) + 1) } : l));
      }
      const line: DraftLine = {
        key: crypto.randomUUID(), product, quantity: '1', unitPrice: '', discountPercent: '0', lotNumber: '', expiresOn: '', serials: '',
        warehouseId: null,
      };
      return [...current, line];
    });
  const change = (key: string, patch: Partial<DraftLine>) => setLines((current) => current.map((l) => (l.key === key ? { ...l, ...patch } : l)));
  const remove = (key: string) => setLines((current) => current.filter((l) => l.key !== key));

  const subtotal = useMemo(
    () =>
      lines.reduce((sum, l) => {
        const value = toNumber(l.quantity) * toNumber(l.unitPrice) * (1 - (toNumber(l.discountPercent) || 0) / 100);
        return Number.isFinite(value) ? sum + value : sum;
      }, 0),
    [lines],
  );
  const complete =
    supplier !== null &&
    lines.length > 0 &&
    lines.every((l) => toNumber(l.quantity) > 0 && toNumber(l.unitPrice) >= 0) &&
    (!isInvoice || supplierNumber.trim() !== '');

  const done = (saved: PurchaseDocument, issued: boolean) => {
    toast({
      variant: 'success',
      title: issued ? text('issued', { number: saved.header.number ?? '' }) : text(existing ? 'savedChanges' : 'saved'),
      description: format.money(saved.header.total, saved.header.currency),
    });
    void navigate({ to: listOf[kind] });
  };
  // La orden que requiere aprobación queda en borrador: se ofrece pedirla.
  const offerApproval = (error: unknown, draftId: string | null) => {
    if (!(error instanceof ApiError) || error.code !== approvalRequired) return;
    const args = error.problem['args'] as Record<string, unknown> | null | undefined;
    const id = typeof args?.['documentId'] === 'string' ? args['documentId'] : draftId;
    if (id) setApprovalDraft(id);
  };

  const save = (issue: boolean) => {
    if (!branchId || !supplier || !complete || saving) return;
    setApprovalDraft(null);
    create.reset();
    replace.reset();
    issueDraft.reset();
    const body = {
      branchId,
      supplierId: supplier.id,
      warehouseId: warehouseId || null,
      notes: notes.trim() || null,
      ...(isInvoice ? { supplierNumber: supplierNumber.trim(), supplierDate: supplierDate || null } : {}),
      ...(usesControl ? { controlNumber: controlNumber.trim() || null } : {}),
      // Lo que la pantalla no captura se conserva: sin enviarlo, el borrador lo perdería al reemplazarse.
      ...(existing?.header.documentDate ? { documentDate: existing.header.documentDate } : {}),
      ...(existing && existing.header.currency !== existing.header.baseCurrency ? { currency: existing.header.currency } : {}),
      lines: lines.map((l): PurchaseLineInput => {
        const serials = serialsOf(l.serials);
        return {
          productId: l.product.productId,
          quantity: decimal(l.quantity),
          unit: l.product.unit,
          unitPrice: decimal(l.unitPrice),
          discountPercent: decimal(l.discountPercent) || '0',
          ...(isInvoice && l.lotNumber.trim() ? { lotNumber: l.lotNumber.trim() } : {}),
          ...(isInvoice && l.expiresOn ? { expiresOn: l.expiresOn } : {}),
          ...(isInvoice && serials.length > 0 ? { serials } : {}),
          ...(l.warehouseId ? { warehouseId: l.warehouseId } : {}),
        };
      }),
    };
    if (existing) {
      // Se guarda el borrador y, si se pidió, se emite con la versión que quedó.
      const id = existing.header.id;
      replace.mutate(
        { id, body: { ...body, rowVersion } },
        {
          onSuccess: (saved) => {
            setRowVersion(saved.header.rowVersion);
            if (!issue) return done(saved, false);
            issueDraft.mutate(
              { id, rowVersion: saved.header.rowVersion },
              { onSuccess: (issued) => done(issued, true), onError: (error) => offerApproval(error, id) },
            );
          },
        },
      );
      return;
    }
    create.mutate({ ...body, issue }, { onSuccess: (saved) => done(saved, issue), onError: (error) => offerApproval(error, null) });
  };

  if (!existing && !org) return <Spinner label={t('common:table.loading')} />;
  if (!branchId) return <p className="text-sm text-muted-foreground">{t('quick.noBranch')}</p>;

  return (
    <>
      <PageHeader
        title={title}
        description={existing ? text('editDescription', { supplier: existing.header.supplierName ?? '' }) : text('description', { branch: branchName ?? '' })}
      />
      <div className="space-y-4">
        <Card className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
          <div className="sm:col-span-2">
            <SearchSelect
              label={t('entry.supplier')}
              searchLabel={t('entry.supplierSearch')}
              emptyOption={t('entry.noSupplier')}
              queryKey={[...purchasingKey, 'suppliers']}
              fetchPage={fetchSuppliers}
              value={supplier}
              onChange={setSupplier}
            />
          </div>
          <Field label={t('entry.warehouse')}>
            {(c) => (
              <NativeSelect {...c} value={warehouseId} onChange={(e) => setWarehouseId(e.target.value)}>
                {warehouses.map((w) => (
                  <option key={w.id} value={w.id}>{`${w.code} · ${w.name}`}</option>
                ))}
              </NativeSelect>
            )}
          </Field>
          {isInvoice ? (
            <>
              <Field label={t('entry.supplierNumber')}>
                {(c) => <Input {...c} value={supplierNumber} maxLength={60} onChange={(e) => setSupplierNumber(e.target.value)} />}
              </Field>
              <Field label={t('entry.supplierDate')}>
                {(c) => <Input {...c} type="date" value={supplierDate} onChange={(e) => setSupplierDate(e.target.value)} />}
              </Field>
              {usesControl ? (
                <Field label={t('entry.controlNumber')}>
                  {(c) => <Input {...c} value={controlNumber} maxLength={30} onChange={(e) => setControlNumber(e.target.value)} />}
                </Field>
              ) : null}
            </>
          ) : null}
          <div className="sm:col-span-2 lg:col-span-4">
            <Field label={t('entry.notes')}>
              {(c) => <Input {...c} value={notes} maxLength={500} onChange={(e) => setNotes(e.target.value)} />}
            </Field>
          </div>
        </Card>

        <ProductSearch onPick={add} />

        <Card className="overflow-x-auto">
          {lines.length === 0 ? (
            <p className="text-sm text-muted-foreground">{t('entry.noLines')}</p>
          ) : (
            <table className="w-full text-sm">
              <caption className="sr-only">{t('entry.lines')}</caption>
              <thead>
                <tr className="text-left text-muted-foreground">
                  <th className="p-2">{t('entry.product')}</th>
                  <th className="p-2">{t('entry.quantity')}</th>
                  <th className="p-2">{t('entry.unitPrice')}</th>
                  <th className="p-2">{t('entry.discount')}</th>
                  {isInvoice ? <th className="p-2">{t('entry.tracking')}</th> : null}
                  <th className="p-2 text-right">{t('entry.net')}</th>
                  <th className="p-2">
                    <span className="sr-only">{t('entry.remove')}</span>
                  </th>
                </tr>
              </thead>
              <tbody>
                {lines.map((l) => {
                  const name = l.product.sku ? `${l.product.sku} · ${l.product.name}` : l.product.name;
                  const net = toNumber(l.quantity) * toNumber(l.unitPrice) * (1 - (toNumber(l.discountPercent) || 0) / 100);
                  const tracked = isInvoice && l.product.type === 'stockable';
                  return (
                    <tr key={l.key} className="border-t border-border align-top">
                      <td className="p-2">
                        <div>{name}</div>
                        <div className="text-xs text-muted-foreground">
                          {l.product.type === 'service' ? t('entry.service') : l.product.unit}
                          {l.warehouseId ? ` · ${warehouses.find((w) => w.id === l.warehouseId)?.name ?? l.warehouseId}` : null}
                        </div>
                      </td>
                      <td className="p-2">
                        <Input aria-label={t('entry.quantityOf', { product: name })} inputMode="decimal" className="w-24" value={l.quantity}
                          onChange={(e) => change(l.key, { quantity: e.target.value })} />
                      </td>
                      <td className="p-2">
                        <Input aria-label={t('entry.unitPriceOf', { product: name })} inputMode="decimal" className="w-32" value={l.unitPrice}
                          onChange={(e) => change(l.key, { unitPrice: e.target.value })} />
                      </td>
                      <td className="p-2">
                        <Input aria-label={t('entry.discountOf', { product: name })} inputMode="decimal" className="w-20" value={l.discountPercent}
                          onChange={(e) => change(l.key, { discountPercent: e.target.value })} />
                      </td>
                      {isInvoice ? (
                        <td className="space-y-1 p-2">
                          {tracked && l.product.tracksLots ? (
                            <Input aria-label={t('entry.lotOf', { product: name })} placeholder={t('quick.lot')} className="w-32" value={l.lotNumber}
                              onChange={(e) => change(l.key, { lotNumber: e.target.value })} />
                          ) : null}
                          {tracked && l.product.tracksExpiry ? (
                            <Input type="date" aria-label={t('entry.expiresOnOf', { product: name })} className="w-40" value={l.expiresOn}
                              onChange={(e) => change(l.key, { expiresOn: e.target.value })} />
                          ) : null}
                          {tracked && l.product.tracksSerials ? (
                            <Input aria-label={t('entry.serialsOf', { product: name })} placeholder={t('quick.serialsPlaceholder')} className="w-48"
                              value={l.serials} onChange={(e) => change(l.key, { serials: e.target.value })} />
                          ) : null}
                        </td>
                      ) : null}
                      <td className="p-2 text-right tabular-nums">{Number.isFinite(net) ? format.number(net) : '—'}</td>
                      <td className="p-2">
                        <Button variant="ghost" size="sm" aria-label={t('entry.removeOne', { product: name })} onClick={() => remove(l.key)}>
                          <X aria-hidden />
                        </Button>
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          )}
        </Card>

        <Card className="flex flex-wrap items-center justify-between gap-4">
          <div>
            <div className="text-sm text-muted-foreground">{t('entry.subtotal')}</div>
            <div className="text-lg font-semibold tabular-nums">{format.number(subtotal)}</div>
            <div className="text-xs text-muted-foreground">{t('entry.taxesOnSave')}</div>
          </div>
          <div className="flex gap-2">
            <Button variant="outline" disabled={!complete || saving} onClick={() => save(false)}>
              {existing ? t('entry.saveChanges') : t('entry.saveDraft')}
            </Button>
            <Button disabled={!complete || saving} onClick={() => save(true)}>
              {text('issue')}
            </Button>
          </div>
        </Card>

        {saveError ? <ErrorState error={saveError} /> : null}
        {approvalDraft ? (
          <Card className="flex flex-wrap items-center justify-between gap-3">
            <p className="text-sm">{t('entry.approvalHelp')}</p>
            <Button
              disabled={requestApproval.isPending}
              onClick={() =>
                requestApproval.mutate(
                  { orderId: approvalDraft, note: notes.trim() || null },
                  {
                    onSuccess: () => {
                      toast({ variant: 'success', title: t('entry.approvalRequested') });
                      void navigate({ to: listOf[kind] });
                    },
                  },
                )
              }
            >
              {t('entry.requestApproval')}
            </Button>
          </Card>
        ) : null}
        {requestApproval.error ? <ErrorState error={requestApproval.error} /> : null}
      </div>
    </>
  );
}

/**
 * Búsqueda de productos: mientras se escribe muestra lo que coincide por SKU, nombre o código de barras. El lector de código de
 * barras escribe y pulsa Enter: si el código es exacto, o hay un solo resultado, la línea se agrega sin elegir.
 */
function ProductSearch({ onPick }: { onPick: (product: PurchaseProduct) => void }) {
  const { t } = useTranslation('purchasing');
  const [text, setText] = useState('');
  const [entering, setEntering] = useState(false);
  const [failed, setFailed] = useState<unknown>(null);
  const input = useRef<HTMLInputElement>(null);
  const search = useDebouncedValue(text.trim(), 300);
  const found = useQuery({
    queryKey: [...purchasingKey, 'products', search],
    queryFn: ({ signal }) => lookupPurchaseProducts(search, signal),
    enabled: search.length >= MIN_SEARCH,
    staleTime: 30_000,
  });
  const hits = text.trim().length >= MIN_SEARCH && search === text.trim() ? (found.data ?? []) : [];

  const pick = (product: PurchaseProduct) => {
    onPick(product);
    setText('');
    setFailed(null);
    input.current?.focus();
  };

  const onKeyDown = async (event: KeyboardEvent<HTMLInputElement>) => {
    if (event.key !== 'Enter') return;
    event.preventDefault();
    const q = text.trim();
    if (q === '' || entering) return;
    // El lector escribe más rápido que la espera de la búsqueda: Enter busca ya, sin esperarla.
    setEntering(true);
    setFailed(null);
    try {
      const exact = await lookupPurchaseProducts(q, new AbortController().signal);
      if (exact.length === 1 || exact[0]?.byBarcode) pick(exact[0]!);
      else if (exact.length === 0) toast({ variant: 'error', title: t('entry.notFound', { text: q }) });
    } catch (error) {
      setFailed(error);
    } finally {
      setEntering(false);
    }
  };

  const showEmpty = hits.length === 0 && found.isSuccess && search.length >= MIN_SEARCH && search === text.trim() && !found.isFetching;
  return (
    <Card className="space-y-2">
      <label htmlFor="purchase-product-search" className="text-sm font-medium">
        {t('entry.search')}
      </label>
      <Input
        id="purchase-product-search"
        ref={input}
        autoComplete="off"
        placeholder={t('entry.searchPlaceholder')}
        value={text}
        onChange={(e) => setText(e.target.value)}
        onKeyDown={(e) => void onKeyDown(e)}
        aria-busy={entering || found.isFetching}
      />
      {failed ? <ErrorState error={failed} /> : null}
      {found.isError ? <ErrorState error={found.error} /> : null}
      {showEmpty ? <p className="text-sm text-muted-foreground">{t('entry.notFound', { text: search })}</p> : null}
      {hits.length > 0 ? (
        <ul aria-label={t('entry.results')} className="max-h-72 divide-y divide-border overflow-y-auto rounded-md border border-border">
          {hits.map((hit) => (
            <li key={`${hit.productId}-${hit.unit}`}>
              <button type="button" className="flex w-full justify-between px-3 py-2 text-left text-sm hover:bg-accent" onClick={() => pick(hit)}>
                <span>{`${hit.sku} · ${hit.name}`}</span>
                <span className="text-muted-foreground">{hit.type === 'service' ? t('entry.service') : hit.unit}</span>
              </button>
            </li>
          ))}
        </ul>
      ) : null}
    </Card>
  );
}
