import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { TriangleAlert, X } from 'lucide-react';
import { useEffect, useMemo, useRef, useState, type KeyboardEvent, type RefObject } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate, useParams } from '@tanstack/react-router';
import {
  calculateDraft,
  customerChoice,
  fetchSalesDocument,
  isEditableDraft,
  lookupProducts,
  salesKey,
  useCreateSalesDocument,
  useRequestApproval,
  useSaveSalesDraft,
  type ApprovalKind,
  type PaymentKind,
  type ProductHit,
  type SalesDocument,
  type SalesDraft,
  type EntryKind,
} from './api';
import { firstLine, type CollectionLine } from './collection';
import { CollectionPanel } from './CollectionPanel';
import { NewCustomerDialog } from './NewCustomerDialog';
import { useSettlement } from './useSettlement';
import { fetchParties, permissions as partyPermissions, useParty, useSalespeople } from '@/features/parties/api';
import { RATE_DECIMALS } from '@/features/currencies/useCurrencyText';
import { useWarehouses } from '@/features/inventory/api';
import { permissions as receivablesPermissions, receivablesKey } from '@/features/receivables/api';
import { worthsKey } from '@/features/receivables/worth';
import { ApiError } from '@/shared/api/problem';
import { usePermissions } from '@/shared/auth/me';
import { useFormat } from '@/shared/i18n/useFormat';
import { useActiveOrg } from '@/shared/layout/org';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { useShortcut } from '@/shared/shortcuts/context';
import { Button } from '@/shared/ui/button';
import type { DataTableQuery } from '@/shared/ui/data-table/types';
import { useDebouncedValue } from '@/shared/ui/data-table/useDebouncedValue';
import { ErrorState } from '@/shared/ui/ErrorState';
import { CheckboxField, Field } from '@/shared/ui/field';
import { Input, NativeSelect } from '@/shared/ui/input';
import { Card, Kbd, PageHeader, Spinner } from '@/shared/ui/misc';
import { SearchSelect, type Choice } from '@/shared/ui/search-select';
import { toast } from '@/shared/ui/toast-store';

interface DraftLine {
  key: string;
  product: ProductHit;
  quantity: string;
  discountPercent: string;
  /** Unidad de la línea de un borrador cargado; las nuevas usan la de venta del producto. */
  unit?: string;
}

/** Borrador que se edita: el documento y su cliente ya resuelto para el selector. */
interface Existing {
  document: SalesDocument;
  customer: Choice;
}

interface Payment {
  kind: PaymentKind;
  creditDays: string;
  installmentCount: string;
  intervalDays: string;
}

/** El vendedor del documento: vacío = el asignado al cliente (lo resuelve la Api), «none» = ninguno, o el id del elegido. */
const NO_SALESPERSON = 'none';

const approvalCodes: Record<string, ApprovalKind> = {
  'sales.discount.approval_required': 'discount',
  'sales.credit.approval_required': 'credit',
};

const fetchCustomers = async (query: DataTableQuery, signal: AbortSignal) => {
  const found = await fetchParties({ ...query, filters: { ...query.filters, roles: 'customer', status: 'active' } }, signal);
  return { ...found, items: found.items.map(customerChoice) };
};

const toNumber = (value: string) => (value.trim() === '' ? 0 : Number(value.replace(',', '.')));
const isPositive = (value: string) => Number.isFinite(toNumber(value)) && toNumber(value) > 0;

/** Factura de mostrador: se emite y la pantalla queda lista para la siguiente. */
export const QuickInvoicePage = () => <SalesEntryPage kind="invoices" />;
/** Venta de mostrador, de contado, para quien atiende la caja. */
export const CounterSalePage = () => <SalesEntryPage kind="pos-tickets" />;
/** Cotización nueva: borrador o emitida, con su vigencia. */
export const NewQuotePage = () => <SalesEntryPage kind="quotes" />;
/** Pedido nuevo: al emitirlo reserva las existencias. */
export const NewOrderPage = () => <SalesEntryPage kind="orders" />;
/** Cotización en borrador, en la misma pantalla de captura. */
export const EditQuotePage = () => <EditDraftPage kind="quotes" />;
/** Pedido en borrador, en la misma pantalla de captura. */
export const EditOrderPage = () => <EditDraftPage kind="orders" />;
/** Factura en borrador (por ejemplo, la que espera una aprobación): al emitir se revalidan descuento y crédito. */
export const EditInvoicePage = () => <EditDraftPage kind="invoices" />;
/** Tiquete en borrador: el que esperaba una aprobación. */
export const EditPosTicketPage = () => <EditDraftPage kind="pos-tickets" />;

const listOf = { quotes: '/sales/quotes', orders: '/sales/orders', invoices: '/sales/invoices', 'pos-tickets': '/sales/pos-tickets' } as const;
const editRouteOf = {
  quotes: '/app/sales/quotes/$id/edit',
  orders: '/app/sales/orders/$id/edit',
  invoices: '/app/sales/invoices/$id/edit',
  'pos-tickets': '/app/sales/pos-tickets/$id/edit',
} as const;

const plain = (value: number | string) => String(Number(value));

/** Las líneas de un borrador como líneas de la pantalla: se muestran con su descripción, sin consultar el catálogo. */
function linesOf(document: SalesDocument): DraftLine[] {
  return document.lines.flatMap((line) =>
    line.productId === null
      ? []
      : [
          {
            key: line.id,
            product: {
              productId: line.productId,
              sku: '',
              name: line.description,
              type: '',
              unit: line.unit,
              baseUnit: line.unit,
              unitPrice: line.unitPrice,
              priceCurrency: document.header.currency,
              priceIncludesTax: line.priceIncludesTax,
              available: null,
              byBarcode: false,
            },
            quantity: plain(line.quantity),
            discountPercent: plain(line.discountPercent),
            unit: line.unit,
          },
        ],
  );
}

/** Carga el borrador y su cliente; emitido o anulado ya no se edita. */
function EditDraftPage({ kind }: { kind: EntryKind }) {
  const { t } = useTranslation('sales');
  const { id } = useParams({ from: editRouteOf[kind] });
  const found = useQuery({
    // Fuera de las claves de ventas: al guardar o emitir se invalidan, y recargar el borrador mientras se edita lo cambiaría
    // bajo la pantalla (emitido, se mostraría «no editable» en vez de volver a la lista).
    queryKey: ['sales-draft-edit', kind, id],
    queryFn: ({ signal }) => fetchSalesDocument(kind, id, signal),
    staleTime: Infinity,
    refetchOnWindowFocus: false,
    // Siempre la versión vigente al abrir: editar sobre una copia vieja chocaría al guardar.
    gcTime: 0,
  });
  usePageTitle(t(`entry.${kind}.editTitle`));
  if (found.isPending) return <Spinner label={t('common:table.loading')} />;
  if (found.isError) return <ErrorState error={found.error} onRetry={() => void found.refetch()} />;
  const document = found.data;
  if (!isEditableDraft(document) || !document.header.partyId) {
    return (
      <div className="space-y-3">
        <PageHeader title={t(`entry.${kind}.editTitle`)} />
        <p role="status" className="text-sm text-muted-foreground">
          {t(document.header.status === 'draft' ? 'entry.linked' : 'entry.notEditable')}
        </p>
        <Button variant="outline" asChild>
          <Link to={listOf[kind]}>{t('entry.backToList')}</Link>
        </Button>
      </div>
    );
  }
  return <EditWithCustomer kind={kind} document={document} partyId={document.header.partyId} />;
}

function EditWithCustomer({ kind, document, partyId }: { kind: EntryKind; document: SalesDocument; partyId: string }) {
  const { t } = useTranslation('sales');
  const party = useParty(partyId);
  if (party.isPending) return <Spinner label={t('common:table.loading')} />;
  // Sin poder leer el tercero se edita igual: el selector muestra su identificador hasta que se cambie.
  const p = party.data?.party;
  const customer: Choice = p ? customerChoice(p) : { id: partyId, label: partyId };
  return <SalesEntryPage key={document.header.id} kind={kind} existing={{ document, customer }} />;
}

/**
 * Captura de documentos de venta hecha para el teclado: F2 busca (lector de código de barras o texto), Enter agrega, + y −
 * cambian la cantidad, Supr quita la línea y Ctrl+Enter emite. Los totales los calcula la Api mientras se escribe.
 */
function SalesEntryPage({ kind, existing }: { kind: EntryKind; existing?: Existing }) {
  const { t } = useTranslation('sales');
  const isInvoice = kind === 'invoices';
  const isTicket = kind === 'pos-tickets';
  /** Se atiende un cliente tras otro, y la venta de contado se puede cobrar aquí mismo. */
  const atCounter = isInvoice || isTicket;
  // La factura rápida conserva sus textos; los demás tienen los suyos.
  const text = (key: 'title' | 'description' | 'lines' | 'issued' | 'approvalRequestedHelp', args?: Record<string, string>) =>
    t(isInvoice ? `quick.${key}` : `entry.${kind}.${key}`, args ?? {});
  const title = existing ? t(`entry.${kind}.editTitle`) : text('title');
  usePageTitle(title);
  const original = existing?.document;
  const navigate = useNavigate();
  const org = useActiveOrg();
  const branch = org?.branch ?? null;
  const warehouses = useWarehouses().filter((w) => w.branchId === branch?.id && w.type !== 'transit' && w.isActive);
  const [warehouseId, setWarehouseId] = useState(original?.lines[0]?.warehouseId ?? '');
  const warehouse = warehouses.find((w) => w.id === warehouseId) ?? warehouses[0];
  const [customer, setCustomer] = useState<Choice | null>(existing?.customer ?? null);
  const [salesperson, setSalesperson] = useState(original ? (original.salespersonId ?? NO_SALESPERSON) : '');
  // Con otro cliente se propone otra vez el suyo: no se le atribuye la venta al del anterior.
  const chooseCustomer = (chosen: Choice | null) => {
    setCustomer(chosen);
    if (chosen?.id !== customer?.id) setSalesperson('');
  };
  const queryClient = useQueryClient();
  const can = usePermissions();
  const canCreateCustomer = can(partyPermissions.manage);
  // Lo buscado al pedir el alta; null con el diálogo cerrado.
  const [newCustomer, setNewCustomer] = useState<string | null>(null);
  const [payment, setPayment] = useState<Payment>(() =>
    original
      ? {
          kind: original.paymentKind as PaymentKind,
          creditDays: String(original.creditDays || 30),
          installmentCount: String(original.installmentCount || 3),
          intervalDays: String(original.intervalDays || 30),
        }
      : { kind: 'cash', creditDays: '30', installmentCount: '3', intervalDays: '30' },
  );
  const [globalDiscount, setGlobalDiscount] = useState(original ? plain(original.globalDiscountPercent) : '0');
  const [validUntil, setValidUntil] = useState(original?.validUntil ?? '');
  const [lines, setLines] = useState<DraftLine[]>(() => (original ? linesOf(original) : []));
  // La versión del borrador que se edita; avanza con cada guardado.
  const [rowVersion, setRowVersion] = useState(original?.header.rowVersion ?? 0);
  const saveDraft = useSaveSalesDraft(kind);
  const search = useRef<HTMLInputElement>(null);
  const quantities = useRef(new Map<string, HTMLInputElement>());
  const create = useCreateSalesDocument(kind);
  const requestApproval = useRequestApproval(kind);

  const draft = useMemo((): SalesDraft | null => {
    // La Api exige el cliente: sin él no hay cálculo ni emisión.
    if (!branch || !customer || lines.length === 0 || !lines.every((l) => isPositive(l.quantity))) return null;
    return {
      branchId: branch.id,
      partyId: customer.id,
      warehouseId: warehouse?.id ?? null,
      ...(salesperson === NO_SALESPERSON ? { withoutSalesperson: true } : salesperson ? { salespersonId: salesperson } : {}),
      payment: {
        kind: payment.kind,
        // En cuotas, la primera vence hoy y las demás cada intervalo.
        creditDays: payment.kind === 'credit' ? payment.creditDays || '0' : 0,
        installmentCount: payment.kind === 'installments' ? payment.installmentCount || '0' : 0,
        intervalDays: payment.kind === 'installments' ? payment.intervalDays || '0' : 0,
      },
      lines: lines.map((l) => ({
        productId: l.product.productId,
        quantity: l.quantity,
        discountPercent: l.discountPercent || '0',
        ...(l.unit ? { unit: l.unit } : {}),
      })),
      globalDiscountPercent: globalDiscount || '0',
      // Sin fecha, la Api toma la vigencia configurada para la sucursal.
      ...(kind === 'quotes' && validUntil ? { validUntil } : {}),
    };
  }, [branch, customer, salesperson, warehouse, payment, lines, globalDiscount, kind, validUntil]);

  const pendingDraft = useDebouncedValue(draft, 350);
  const totals = useQuery({
    queryKey: [...salesKey, 'calculate', pendingDraft],
    queryFn: ({ signal }) => calculateDraft(kind, pendingDraft!, signal),
    enabled: pendingDraft !== null,
    placeholderData: keepPreviousData,
    meta: { suppressErrorToast: true },
  });
  const calculation = draft ? totals.data : undefined;

  const currency = calculation?.header.currency ?? org?.company.baseCurrency ?? '';
  const [collect, setCollect] = useState(true);
  // Con su moneda: al cambiar de empresa, lo escrito en la otra no sirve.
  const [collected, setCollected] = useState<{ currency: string; lines: CollectionLine[] } | null>(null);
  const collectionLines = collected?.currency === currency ? collected.lines : [firstLine(currency)];
  const canCollect = atCounter && payment.kind === 'cash' && can(receivablesPermissions.receiptCreate);
  const collecting = canCollect && collect;
  // Se cobra el total de lo que está en pantalla, no el de un cálculo que aún va en camino.
  const isSettled = draft !== null && pendingDraft === draft && totals.isSuccess && !totals.isPlaceholderData && !totals.isFetching;
  const payable = isSettled && calculation ? calculation.header.payableTotal : null;
  // Una venta sin nada que pagar (todo en promoción) se emite sin recibo.
  const isFree = payable !== null && Number(payable) === 0;
  const { settlement, worth, error: worthError } = useSettlement(collecting ? collectionLines : [], payable, currency, branch?.id);
  const payments = collecting && !isFree && settlement.status === 'ready' ? settlement.payments : null;
  const received = useRef<HTMLInputElement>(null);
  /** La venta que se acaba de cobrar: el vuelto sigue a la vista mientras se entrega. */
  const [lastSale, setLastSale] = useState<{ number: string; receipt: string; change: string; currency: string } | null>(null);

  const add = (product: ProductHit) => {
    setLines((current) => {
      const existing = current.find((l) => l.product.productId === product.productId);
      if (existing) {
        return current.map((l) => (l === existing ? { ...l, quantity: String(toNumber(l.quantity) + 1) } : l));
      }
      return [...current, { key: crypto.randomUUID(), product, quantity: '1', discountPercent: '0' }];
    });
  };
  // Sobre el estado vigente, no el del último render: varias pulsaciones seguidas suman todas.
  const bump = (key: string, delta: number) =>
    setLines((current) =>
      current.map((l) => {
        const next = toNumber(l.quantity) + delta;
        return l.key === key && next > 0 ? { ...l, quantity: String(next) } : l;
      }),
    );
  const change = (key: string, patch: Partial<DraftLine>) => setLines((current) => current.map((l) => (l.key === key ? { ...l, ...patch } : l)));
  const focusLine = (index: number) => {
    const line = lines[index];
    if (!line) {
      search.current?.focus();
      return;
    }
    const input = quantities.current.get(line.key);
    input?.focus();
    input?.select();
  };
  const remove = (index: number) => {
    setLines((current) => current.filter((_, i) => i !== index));
    // Tras quitarla, la que ocupa su lugar (o la anterior); sin líneas, la búsqueda.
    requestAnimationFrame(() => {
      const next = lines.filter((_, i) => i !== index)[Math.min(index, lines.length - 2)];
      const input = next ? quantities.current.get(next.key) : null;
      (input ?? search.current)?.focus();
    });
  };

  const reset = () => {
    setLines([]);
    setGlobalDiscount('0');
    setCollected(null);
    search.current?.focus();
  };

  const format = useFormat();
  const saving = create.isPending || saveDraft.isPending;
  const saveError = original ? saveDraft.error : create.error;
  const canIssue = draft !== null && !saving && (!collecting || isFree || payments !== null);
  const save = (issued: boolean) => {
    if (!draft || saving || (issued && !canIssue)) return;
    const paid = issued ? payments : null;
    const change = settlement.status === 'ready' ? settlement.change : '0';
    // El total pudo cambiar entre el cálculo y la emisión (una tasa nueva): se vuelve a pedir.
    const onError = () => {
      void queryClient.invalidateQueries({ queryKey: [...salesKey, 'calculate'] });
      void queryClient.invalidateQueries({ queryKey: worthsKey });
    };
    const onSuccess = (document: SalesDocument) => {
      if (issued) {
        const { number, currency: paidIn } = document.header;
        setLastSale(document.receipt ? { number: number ?? '', receipt: document.receipt.number, change, currency: paidIn } : null);
        // El recibo entró en la cartera y en el turno.
        if (document.receipt) void queryClient.invalidateQueries({ queryKey: receivablesKey });
      }
      toast({
        variant: 'success',
        title: issued ? text('issued', { number: document.header.number ?? '' }) : t(`entry.${kind}.saved`),
        description: format.money(document.header.total, document.header.currency),
      });
      // En el mostrador se sigue con la siguiente factura; cotizaciones y pedidos se siguen desde su lista.
      // Editando un borrador, se vuelve a su lista.
      if (atCounter && !original) reset();
      else void navigate({ to: listOf[kind] });
    };
    if (original) {
      saveDraft.mutate(
        {
          id: original.header.id,
          body: draft,
          rowVersion,
          issue: issued,
          payments: paid,
          issueKey: crypto.randomUUID(),
          onSaved: (d) => setRowVersion(d.header.rowVersion),
        },
        { onSuccess, onError },
      );
    } else {
      create.mutate({ ...draft, issue: issued, ...(paid ? { payments: paid } : {}) }, { onSuccess, onError });
    }
  };
  const issue = () => save(true);
  useShortcut('invoice.search', (event) => {
    event.preventDefault();
    search.current?.focus();
    search.current?.select();
  });
  useShortcut('invoice.issue', (event) => {
    event.preventDefault();
    issue();
  });
  useShortcut('invoice.collect', (event) => {
    event.preventDefault();
    received.current?.focus();
    received.current?.select();
  });
  // Lista para escanear al abrir la pantalla o cambiar de sucursal.
  const branchId = branch?.id;
  useEffect(() => search.current?.focus(), [branchId]);
  const pendingApproval = approvalOf(saveError, original?.header.id);
  const shortages = stockShortages(lines);

  if (!org) return <Spinner label={t('common:table.loading')} />;
  if (!branch) return <p className="text-sm text-muted-foreground">{t('quick.noBranch')}</p>;

  return (
    <>
      <PageHeader title={title} description={text('description', { branch: branch.name })} />
      {original && original.header.branchId !== branch.id ? (
        <p role="alert" className="mb-4 text-sm text-amber-700 dark:text-amber-400">{t('entry.otherBranch')}</p>
      ) : null}
      <div className="grid gap-6 lg:grid-cols-[minmax(0,1fr)_20rem]">
        <div className="space-y-4">
          <Card className="space-y-4">
            <SearchSelect
              label={t('quick.customer')}
              searchLabel={t('quick.customerSearch')}
              emptyOption={t('quick.noCustomer')}
              queryKey={[...salesKey, 'customers']}
              fetchPage={fetchCustomers}
              value={customer}
              onChange={chooseCustomer}
              create={
                canCreateCustomer
                  ? { label: t('quick.newCustomer'), notFound: (text) => t('quick.customerNotFound', { text }), onCreate: setNewCustomer }
                  : undefined
              }
            />
            <NewCustomerDialog
              open={newCustomer !== null}
              search={newCustomer ?? ''}
              onClose={() => setNewCustomer(null)}
              onCreated={(created) => {
                chooseCustomer(created);
                setNewCustomer(null);
                void queryClient.invalidateQueries({ queryKey: [...salesKey, 'customers'] });
              }}
            />
            <div className="grid gap-4 sm:grid-cols-3">
              <SalespersonField
                customerId={customer?.id}
                companyId={branch.companyId}
                saved={original?.salespersonId ? { id: original.salespersonId, name: original.salespersonName ?? original.salespersonId } : null}
                value={salesperson}
                onChange={setSalesperson}
              />
              <Field label={t('quick.warehouse')}>
                {(c) => (
                  <NativeSelect {...c} value={warehouse?.id ?? ''} onChange={(e) => setWarehouseId(e.target.value)}>
                    {warehouses.map((w) => (
                      <option key={w.id} value={w.id}>
                        {`${w.code} · ${w.name}`}
                      </option>
                    ))}
                  </NativeSelect>
                )}
              </Field>
              {isTicket ? null : <PaymentFields value={payment} onChange={setPayment} />}
              {kind === 'quotes' ? (
                <Field label={t('entry.validUntil')} help={t('entry.validUntilHelp')}>
                  {(c) => <Input {...c} type="date" value={validUntil} onChange={(e) => setValidUntil(e.target.value)} />}
                </Field>
              ) : null}
            </div>
          </Card>
          <ProductSearch
            inputRef={search}
            branchId={branch.id}
            partyId={customer?.id}
            warehouseId={warehouse?.id}
            onPick={add}
            onLeave={() => focusLine(0)}
          />
          <Card className="overflow-x-auto">
            <table className="w-full text-sm">
              <caption className="sr-only">{text('lines')}</caption>
              <thead className="border-b border-border text-left">
                <tr>
                  <th scope="col" className="py-2 pr-3 font-medium">{t('quick.product')}</th>
                  <th scope="col" className="w-28 py-2 pr-3 font-medium">{t('quick.quantity')}</th>
                  <th scope="col" className="w-24 py-2 pr-3 font-medium">{t('quick.discount')}</th>
                  <th scope="col" className="py-2 pr-3 text-right font-medium">{t('quick.unitPrice')}</th>
                  <th scope="col" className="py-2 pr-3 text-right font-medium">{t('quick.lineTotal')}</th>
                  <th scope="col" className="w-10 py-2">
                    <span className="sr-only">{t('quick.remove')}</span>
                  </th>
                </tr>
              </thead>
              <tbody>
                {lines.length === 0 ? (
                  <tr>
                    <td colSpan={6} className="py-6 text-center text-muted-foreground">
                      {t('quick.empty')}
                    </td>
                  </tr>
                ) : null}
                {lines.map((line, index) => {
                  const calculated = calculation?.lines[index];
                  const priced = calculated?.productId === line.product.productId ? calculated : undefined;
                  const shortage = shortages.get(line.product.productId);
                  // Las líneas cargadas de un borrador no traen el SKU: se muestran con su descripción.
                  const name = line.product.sku ? `${line.product.sku} · ${line.product.name}` : line.product.name;
                  const onQuantityKey = (event: KeyboardEvent<HTMLInputElement>) => {
                    const input = event.currentTarget;
                    // Ctrl/⌘ + tecla son atajos de la pantalla (Ctrl+Enter emite).
                    if (event.ctrlKey || event.metaKey) return;
                    if (event.key === '+' || event.key === '-') {
                      event.preventDefault();
                      bump(line.key, event.key === '+' ? 1 : -1);
                    } else if (event.key === 'Delete' && input.selectionStart === input.value.length) {
                      event.preventDefault();
                      remove(index);
                    } else if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
                      event.preventDefault();
                      focusLine(index + (event.key === 'ArrowDown' ? 1 : -1));
                    } else if (event.key === 'Enter' || event.key === 'Escape') {
                      event.preventDefault();
                      search.current?.focus();
                    }
                  };
                  return (
                    <tr key={line.key} className="border-b border-border last:border-0 align-top">
                      <td className="py-2 pr-3">
                        <div>{name}</div>
                        {shortage !== undefined ? (
                          <p className="mt-1 flex items-center gap-1 text-xs text-amber-700 dark:text-amber-400">
                            <TriangleAlert className="size-3.5" aria-hidden />
                            {t('quick.stockShort', { available: format.quantity(shortage) })}
                          </p>
                        ) : null}
                      </td>
                      <td className="py-2 pr-3">
                        <Input
                          ref={(input) => {
                            if (input) quantities.current.set(line.key, input);
                            else quantities.current.delete(line.key);
                          }}
                          aria-label={t('quick.quantityOf', { name })}
                          inputMode="decimal"
                          value={line.quantity}
                          aria-invalid={isPositive(line.quantity) ? undefined : true}
                          onChange={(e) => change(line.key, { quantity: e.target.value })}
                          onKeyDown={onQuantityKey}
                        />
                      </td>
                      <td className="py-2 pr-3">
                        <Input
                          aria-label={t('quick.discountOf', { name })}
                          inputMode="decimal"
                          value={line.discountPercent}
                          onChange={(e) => change(line.key, { discountPercent: e.target.value })}
                          onKeyDown={(e) => {
                            if ((e.key === 'Enter' || e.key === 'Escape') && !e.ctrlKey && !e.metaKey) {
                              e.preventDefault();
                              search.current?.focus();
                            }
                          }}
                        />
                      </td>
                      <td className="py-2 pr-3 text-right tabular-nums">
                        {priced && calculation ? format.money(priced.unitPrice, calculation.header.currency) : '—'}
                      </td>
                      <td className="py-2 pr-3 text-right tabular-nums">
                        {priced && calculation ? format.money(priced.total, calculation.header.currency) : '—'}
                      </td>
                      <td className="py-2">
                        <Button variant="ghost" size="icon" aria-label={t('quick.removeLine', { name })} onClick={() => remove(index)}>
                          <X aria-hidden />
                        </Button>
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </Card>
        </div>
        <aside className="space-y-4" aria-label={t('quick.totals')}>
          {lastSale ? (
            <Card className="space-y-1" role="status">
              <p className="text-sm">{t('collect.done', { number: lastSale.number, receipt: lastSale.receipt })}</p>
              <p className="flex justify-between gap-2 text-lg font-semibold">
                <span>{t('collect.change')}</span>
                <span className="tabular-nums">{format.money(lastSale.change, lastSale.currency)}</span>
              </p>
            </Card>
          ) : null}
          <Card className="space-y-3">
            <Field label={t('quick.globalDiscount')}>
              {(c) => <Input {...c} inputMode="decimal" value={globalDiscount} onChange={(e) => setGlobalDiscount(e.target.value)} />}
            </Field>
            {lines.length > 0 && !customer ? (
              <p role="status" className="text-sm text-amber-700 dark:text-amber-400">
                {t('quick.chooseCustomer')}
              </p>
            ) : (
              <Totals calculation={calculation} loading={totals.isFetching} />
            )}
            {totals.isError && draft ? <ErrorState error={totals.error} /> : null}
            {shortages.size > 0 ? (
              <p role="status" className="text-sm text-amber-700 dark:text-amber-400">
                {t('quick.shortages', { count: shortages.size })}
              </p>
            ) : null}
            {canCollect ? (
              <CheckboxField label={t('collect.now')} help={t('collect.nowHelp')} checked={collect} onChange={setCollect} />
            ) : isTicket ? (
              <p className="text-sm text-muted-foreground">{t('collect.notAllowed')}</p>
            ) : null}
            {collecting && draft && !isFree ? (
              <CollectionPanel
                lines={collectionLines}
                onChange={(changed) => setCollected({ currency, lines: changed })}
                currency={currency}
                branchId={branch.id}
                settlement={settlement}
                worth={worth}
                error={worthError}
                amountRef={received}
              />
            ) : null}
            <Button className="w-full" disabled={!canIssue} onClick={issue}>
              {t(collecting && !isFree ? 'collect.issue' : 'quick.issue')}
              <Kbd className="ml-2">Ctrl+Enter</Kbd>
            </Button>
            {atCounter && !original ? null : (
              <Button variant="outline" className="w-full" disabled={!draft || saving} onClick={() => save(false)}>
                {t('entry.saveDraft')}
              </Button>
            )}
            <p className="text-xs text-muted-foreground">{t('quick.keysHelp')}</p>
          </Card>
          {saveError ? (
            <div className="space-y-2">
              <ErrorState error={saveError} />
              {pendingApproval ? (
                <Button
                  variant="outline"
                  className="w-full"
                  disabled={requestApproval.isPending}
                  onClick={() =>
                    requestApproval.mutate(
                      { documentId: pendingApproval.documentId, approval: pendingApproval.kind },
                      {
                        onSuccess: () => {
                          toast({ variant: 'success', title: t('quick.approvalRequested'), description: text('approvalRequestedHelp') });
                          create.reset();
                          saveDraft.reset();
                          if (original) void navigate({ to: listOf[kind] });
                          else reset();
                        },
                      },
                    )
                  }
                >
                  {t(`quick.requestApproval.${pendingApproval.kind}`)}
                </Button>
              ) : null}
              {requestApproval.error ? <ErrorState error={requestApproval.error} /> : null}
            </div>
          ) : null}
        </aside>
      </div>
    </>
  );
}

/** La emisión quedó en borrador esperando una aprobación: el error trae el documento (o es el borrador que se edita). */
function approvalOf(error: unknown, editing?: string): { kind: ApprovalKind; documentId: string } | null {
  if (!(error instanceof ApiError)) return null;
  const kind = approvalCodes[error.code];
  const documentId = (error.problem['args'] as Record<string, unknown> | undefined)?.['documentId'] ?? editing;
  return kind && typeof documentId === 'string' ? { kind, documentId } : null;
}

/** Productos cuya cantidad total supera lo disponible en el almacén, con lo que hay. */
function stockShortages(lines: DraftLine[]): Map<string, number> {
  const wanted = new Map<string, { quantity: number; available: number }>();
  for (const line of lines) {
    if (line.product.available === null) continue;
    const entry = wanted.get(line.product.productId) ?? { quantity: 0, available: Number(line.product.available) };
    entry.quantity += toNumber(line.quantity);
    wanted.set(line.product.productId, entry);
  }
  return new Map([...wanted].filter(([, w]) => w.quantity > w.available).map(([id, w]) => [id, w.available]));
}

function ProductSearch({
  inputRef,
  branchId,
  partyId,
  warehouseId,
  onPick,
  onLeave,
}: {
  inputRef: RefObject<HTMLInputElement | null>;
  branchId: string;
  partyId: string | undefined;
  warehouseId: string | undefined;
  onPick: (product: ProductHit) => void;
  onLeave: () => void;
}) {
  const { t } = useTranslation('sales');
  const format = useFormat();
  const queryClient = useQueryClient();
  const [text, setText] = useState('');
  const [active, setActive] = useState(0);
  const typed = useDebouncedValue(text.trim(), 250);
  const options = (q: string) => ({
    queryKey: [...salesKey, 'lookup', branchId, partyId ?? null, warehouseId ?? null, q],
    queryFn: ({ signal }: { signal: AbortSignal }) =>
      lookupProducts({ q, branchId, ...(partyId ? { partyId } : {}), ...(warehouseId ? { warehouseId } : {}) }, signal),
    staleTime: 30_000,
  });
  const found = useQuery({ ...options(typed), enabled: typed !== '', meta: { suppressErrorToast: true } });
  const hits = typed !== '' && typed === text.trim() ? (found.data ?? []) : [];

  const pick = (product: ProductHit) => {
    onPick(product);
    setText('');
    setActive(0);
  };

  const onKeyDown = async (event: KeyboardEvent<HTMLInputElement>) => {
    if (event.ctrlKey || event.metaKey) return;
    if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
      event.preventDefault();
      if (hits.length === 0) {
        if (event.key === 'ArrowDown') onLeave();
        return;
      }
      setActive((i) => (i + (event.key === 'ArrowDown' ? 1 : hits.length - 1)) % hits.length);
    } else if (event.key === 'Escape') {
      setText('');
    } else if (event.key === 'Enter') {
      event.preventDefault();
      const q = text.trim();
      if (q === '') return;
      // Un lector de código de barras escribe y pulsa Enter antes de la pausa de búsqueda: se consulta ya.
      const results = q === typed && found.data ? found.data : await queryClient.fetchQuery(options(q)).catch(() => []);
      const chosen = q === typed ? results[active] : results.length === 1 || results[0]?.byBarcode ? results[0] : undefined;
      if (chosen) pick(chosen);
      else if (results.length === 0) toast({ variant: 'error', title: t('quick.notFound', { text: q }) });
    }
  };

  const listId = 'quick-invoice-results';
  return (
    <Card className="space-y-2">
      <label htmlFor="quick-invoice-search" className="flex items-center justify-between text-sm font-medium">
        {t('quick.search')}
        <Kbd>F2</Kbd>
      </label>
      <Input
        id="quick-invoice-search"
        ref={inputRef}
        autoComplete="off"
        role="combobox"
        aria-expanded={hits.length > 0}
        aria-controls={listId}
        aria-activedescendant={hits[active] ? `${listId}-${active}` : undefined}
        placeholder={t('quick.searchPlaceholder')}
        value={text}
        onChange={(e) => {
          setText(e.target.value);
          setActive(0);
        }}
        onKeyDown={(e) => void onKeyDown(e)}
      />
      {found.isError ? <ErrorState error={found.error} /> : null}
      {found.isFetching && hits.length === 0 && typed !== '' ? <Spinner label={t('common:table.loading')} /> : null}
      {hits.length > 0 ? (
        <ul id={listId} role="listbox" aria-label={t('quick.results')} className="divide-y divide-border rounded-md border border-border">
          {hits.map((hit, index) => (
            <li
              key={hit.productId}
              id={`${listId}-${index}`}
              role="option"
              aria-selected={index === active}
              className={`flex cursor-pointer justify-between gap-3 px-3 py-2 text-sm ${index === active ? 'bg-accent' : ''}`}
              onMouseDown={(e) => {
                e.preventDefault();
                pick(hit);
              }}
            >
              <span>{`${hit.sku} · ${hit.name}`}</span>
              <span className="text-muted-foreground tabular-nums">
                {hit.unitPrice === null ? t('quick.noPrice') : format.money(hit.unitPrice, hit.priceCurrency)}
                {hit.available === null ? null : ` · ${t('quick.available', { available: format.quantity(hit.available) })}`}
              </span>
            </li>
          ))}
        </ul>
      ) : null}
    </Card>
  );
}

/** A quién se le atribuye la venta: se propone el vendedor asignado al cliente y se puede cambiar. */
function SalespersonField({
  customerId,
  companyId,
  saved,
  value,
  onChange,
}: {
  customerId: string | undefined;
  companyId: string;
  /** El que ya tenía el borrador: se sigue viendo aunque ya no esté activo. */
  saved: { id: string; name: string } | null;
  value: string;
  onChange: (value: string) => void;
}) {
  const { t } = useTranslation('sales');
  const customer = useParty(customerId);
  const salespeople = useSalespeople(true);
  const people = (salespeople.data ?? [])
    .filter((p) => p.companyId === null || p.companyId === companyId)
    .map((p) => ({ id: p.id, name: p.displayName }));
  const assignedId = customer.data?.roles.find((r) => r.role === 'customer' && r.isActive)?.salespersonId;
  // Solo si sigue vendiendo: uno retirado no se propone, igual que hace la Api.
  const assigned = people.find((p) => p.id === assignedId);
  const others = people.filter((p) => p !== assigned);
  if (saved && value === saved.id && people.every((p) => p.id !== saved.id)) others.push(saved);
  const loaded = customer.isSuccess && salespeople.isSuccess;
  // El asignado al cliente y «Sin vendedor» no se ofrecen dos veces.
  const isDefault = loaded && (assigned ? value === assigned.id : value === NO_SALESPERSON);
  return (
    <Field label={t('quick.salesperson')}>
      {(c) => (
        <NativeSelect {...c} value={isDefault ? '' : value} onChange={(e) => onChange(e.target.value)}>
          <option value="">
            {assigned
              ? t('quick.salespersonAssigned', { name: assigned.name })
              : t(loaded ? 'quick.noSalesperson' : 'quick.salespersonOfCustomer')}
          </option>
          {loaded && !assigned ? null : <option value={NO_SALESPERSON}>{t('quick.noSalesperson')}</option>}
          {others.map((p) => (
            <option key={p.id} value={p.id}>
              {p.name}
            </option>
          ))}
        </NativeSelect>
      )}
    </Field>
  );
}

function PaymentFields({ value, onChange }: { value: Payment; onChange: (value: Payment) => void }) {
  const { t } = useTranslation('sales');
  return (
    <>
      <Field label={t('quick.payment')}>
        {(c) => (
          <NativeSelect {...c} value={value.kind} onChange={(e) => onChange({ ...value, kind: e.target.value as PaymentKind })}>
            {(['cash', 'credit', 'installments'] as const).map((kind) => (
              <option key={kind} value={kind}>
                {t(`payment.${kind}`)}
              </option>
            ))}
          </NativeSelect>
        )}
      </Field>
      {value.kind === 'credit' ? (
        <Field label={t('quick.creditDays')}>
          {(c) => <Input {...c} inputMode="numeric" value={value.creditDays} onChange={(e) => onChange({ ...value, creditDays: e.target.value })} />}
        </Field>
      ) : null}
      {value.kind === 'installments' ? (
        <div className="grid grid-cols-2 gap-2">
          <Field label={t('quick.installmentCount')}>
            {(c) => (
              <Input {...c} inputMode="numeric" value={value.installmentCount} onChange={(e) => onChange({ ...value, installmentCount: e.target.value })} />
            )}
          </Field>
          <Field label={t('quick.intervalDays')}>
            {(c) => <Input {...c} inputMode="numeric" value={value.intervalDays} onChange={(e) => onChange({ ...value, intervalDays: e.target.value })} />}
          </Field>
        </div>
      ) : null}
    </>
  );
}

/** Totales del cálculo; en bimonetario, también en la moneda de referencia a la tasa vigente (se fija al emitir). */
export function Totals({ calculation, loading }: { calculation: SalesDocument | undefined; loading: boolean }) {
  const { t } = useTranslation('sales');
  const format = useFormat();
  if (!calculation) return <p className="text-sm text-muted-foreground">{t('quick.noTotals')}</p>;
  const { header } = calculation;
  const money = (amount: number | string) => format.money(amount, header.currency);
  const rows: [string, string][] = [
    [t('totals.subtotal'), money(header.subtotal)],
    [t('totals.discount'), money(header.discountTotal)],
    [t('totals.tax'), money(header.taxTotal)],
  ];
  if (Number(header.withholdingTotal) !== 0) rows.push([t('totals.withholding'), money(header.withholdingTotal)]);
  return (
    <div aria-live="polite" aria-busy={loading} className="space-y-1 text-sm">
      <dl className="space-y-1">
        {rows.map(([label, value]) => (
          <div key={label} className="flex justify-between gap-2">
            <dt className="text-muted-foreground">{label}</dt>
            <dd className="tabular-nums">{value}</dd>
          </div>
        ))}
        <div className="flex justify-between gap-2 border-t border-border pt-2 text-base font-semibold">
          <dt>{t('totals.total')}</dt>
          <dd className="tabular-nums">{money(header.total)}</dd>
        </div>
        {header.referenceCurrency && header.referenceTotal !== null ? (
          <div className="flex justify-between gap-2 font-medium">
            <dt>{t('totals.referenceTotal', { currency: header.referenceCurrency })}</dt>
            <dd className="tabular-nums">{format.money(header.referenceTotal, header.referenceCurrency)}</dd>
          </div>
        ) : null}
      </dl>
      {header.referenceCurrency && header.referenceRate !== null ? (
        <p className="text-xs text-muted-foreground">
          {t(header.referenceRateFixed ? 'totals.rateFixed' : 'totals.rateEstimated', {
            // Con los decimales de las tasas: 1 COP = 0,00025 USD no puede verse como 0.
            rate: format.quantity(header.referenceRate, RATE_DECIMALS),
            from: header.referenceCurrency,
            to: header.currency,
          })}
        </p>
      ) : null}
    </div>
  );
}
