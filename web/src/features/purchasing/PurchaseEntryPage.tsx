import { X } from 'lucide-react';
import { useMemo, useRef, useState, type KeyboardEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { useNavigate } from '@tanstack/react-router';
import {
  lookupPurchaseProducts,
  purchasingKey,
  useCreatePurchaseDocument,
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
}

const toNumber = (value: string) => (value.trim() === '' ? NaN : Number(value.replace(',', '.')));
const decimal = (value: string) => value.trim().replace(',', '.');
const serialsOf = (text: string) => text.split(/[\s,;]+/).filter((s) => s !== '');

const fetchSuppliers = async (query: DataTableQuery, signal: AbortSignal) => {
  const found = await fetchParties({ ...query, filters: { ...query.filters, roles: 'supplier', status: 'active' } }, signal);
  return { ...found, items: found.items.map((p): Choice => ({ id: p.id, label: p.idNumber ? `${p.displayName} · ${p.idNumber}` : p.displayName })) };
};

const listOf = { orders: '/purchasing/orders', invoices: '/purchasing/invoices' } as const;

/** Orden de compra nueva: al emitirla puede pedir aprobación según las reglas de la empresa. */
export const NewOrderPage = () => <PurchaseEntryPage kind="orders" />;
/** Compra directa: la factura del proveedor sin orden ni recepción; lo inventariable entra al inventario al emitirla. */
export const DirectPurchasePage = () => <PurchaseEntryPage kind="invoices" />;

function PurchaseEntryPage({ kind }: { kind: EntryKind }) {
  const { t } = useTranslation('purchasing');
  const text = (key: string, options?: Record<string, unknown>) => t(`entry.${kind}.${key}`, options ?? {});
  usePageTitle(text('title'));
  const org = useActiveOrg();
  const branch = org?.branch ?? null;
  const navigate = useNavigate();
  const format = useFormat();
  const warehouses = useWarehouses().filter((w) => w.branchId === branch?.id && w.isActive && w.type !== 'transit');

  const [supplier, setSupplier] = useState<Choice | null>(null);
  const [warehouseChoice, setWarehouseId] = useState<string>('');
  const warehouseId = warehouseChoice || warehouses[0]?.id || '';
  const [supplierNumber, setSupplierNumber] = useState('');
  const [supplierDate, setSupplierDate] = useState('');
  const [notes, setNotes] = useState('');
  const [lines, setLines] = useState<DraftLine[]>([]);
  const create = useCreatePurchaseDocument(kind);
  const requestApproval = useRequestPurchaseApproval();
  const [approvalDraft, setApprovalDraft] = useState<string | null>(null);
  const isInvoice = kind === 'invoices';

  const add = (product: PurchaseProduct) =>
    setLines((current) => {
      // Leer otra vez el mismo producto en la misma unidad suma uno.
      const same = current.find((l) => l.product.productId === product.productId && l.product.unit === product.unit);
      if (same) {
        return current.map((l) => (l === same ? { ...l, quantity: String((toNumber(l.quantity) || 0) + 1) } : l));
      }
      const line: DraftLine = {
        key: crypto.randomUUID(), product, quantity: '1', unitPrice: '', discountPercent: '0', lotNumber: '', expiresOn: '', serials: '',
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

  const save = (issue: boolean) => {
    if (!branch || !supplier || !complete || create.isPending) return;
    setApprovalDraft(null);
    const body = {
      branchId: branch.id,
      supplierId: supplier.id,
      warehouseId: warehouseId || null,
      notes: notes.trim() || null,
      ...(isInvoice ? { supplierNumber: supplierNumber.trim(), supplierDate: supplierDate || null } : {}),
      issue,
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
        };
      }),
    };
    create.mutate(body, {
      onSuccess: (saved: PurchaseDocument) => {
        toast({
          variant: 'success',
          title: issue ? text('issued', { number: saved.header.number ?? '' }) : text('saved'),
          description: format.money(saved.header.total, saved.header.currency),
        });
        void navigate({ to: listOf[kind] });
      },
      onError: (error) => {
        // La orden que requiere aprobación queda en borrador: se ofrece pedirla.
        const args = error instanceof ApiError ? (error.problem['args'] as Record<string, unknown> | null | undefined) : null;
        if (error instanceof ApiError && error.code === 'purchasing.order.approval_required' && typeof args?.['documentId'] === 'string') {
          setApprovalDraft(args['documentId']);
        }
      },
    });
  };

  if (!org) return <Spinner label={t('common:table.loading')} />;
  if (!branch) return <p className="text-sm text-muted-foreground">{t('quick.noBranch')}</p>;

  return (
    <>
      <PageHeader title={text('title')} description={text('description', { branch: branch.name })} />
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
                  const name = `${l.product.sku} · ${l.product.name}`;
                  const net = toNumber(l.quantity) * toNumber(l.unitPrice) * (1 - (toNumber(l.discountPercent) || 0) / 100);
                  const tracked = isInvoice && l.product.type === 'stockable';
                  return (
                    <tr key={l.key} className="border-t border-border align-top">
                      <td className="p-2">
                        <div>{name}</div>
                        <div className="text-xs text-muted-foreground">
                          {l.product.type === 'service' ? t('entry.service') : l.product.unit}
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
            <Button variant="outline" disabled={!complete || create.isPending} onClick={() => save(false)}>
              {t('entry.saveDraft')}
            </Button>
            <Button disabled={!complete || create.isPending} onClick={() => save(true)}>
              {text('issue')}
            </Button>
          </div>
        </Card>

        {create.error ? <ErrorState error={create.error} /> : null}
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

/** Búsqueda de productos: el lector de código de barras escribe y pulsa Enter; con varios resultados se elige de la lista. */
function ProductSearch({ onPick }: { onPick: (product: PurchaseProduct) => void }) {
  const { t } = useTranslation('purchasing');
  const [text, setText] = useState('');
  const [hits, setHits] = useState<PurchaseProduct[]>([]);
  const [searching, setSearching] = useState(false);
  const [failed, setFailed] = useState<unknown>(null);
  const input = useRef<HTMLInputElement>(null);

  const pick = (product: PurchaseProduct) => {
    onPick(product);
    setHits([]);
    setText('');
    input.current?.focus();
  };

  const onKeyDown = async (event: KeyboardEvent<HTMLInputElement>) => {
    if (event.key !== 'Enter') return;
    event.preventDefault();
    const q = text.trim();
    if (q === '' || searching) return;
    setSearching(true);
    setFailed(null);
    try {
      const found = await lookupPurchaseProducts(q, new AbortController().signal);
      if (found.length === 1 || found[0]?.byBarcode) pick(found[0]!);
      else if (found.length === 0) toast({ variant: 'error', title: t('entry.notFound', { text: q }) });
      else setHits(found);
    } catch (error) {
      setFailed(error);
    } finally {
      setSearching(false);
    }
  };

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
        aria-busy={searching}
      />
      {failed ? <ErrorState error={failed} /> : null}
      {hits.length > 0 ? (
        <ul aria-label={t('entry.results')} className="divide-y divide-border rounded-md border border-border">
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
