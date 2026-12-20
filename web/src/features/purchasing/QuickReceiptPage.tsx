import { useQuery } from '@tanstack/react-query';
import { useNavigate, useSearch } from '@tanstack/react-router';
import { useEffect, useRef, useState, type KeyboardEvent } from 'react';
import { useTranslation } from 'react-i18next';
import {
  fetchPendingReceipts,
  fetchReceivable,
  pendingReceiptsKey,
  receivableKey,
  scanOrderLine,
  useReceiveOrder,
  type PurchaseDocument,
  type ReceiptLine,
  type ReceivableLine,
} from './api';
import { useFormat } from '@/shared/i18n/useFormat';
import { useActiveOrg } from '@/shared/layout/org';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { Button } from '@/shared/ui/button';
import { ErrorState } from '@/shared/ui/ErrorState';
import { Field } from '@/shared/ui/field';
import { Input, NativeSelect } from '@/shared/ui/input';
import { Card, Kbd, PageHeader, Spinner } from '@/shared/ui/misc';
import { toast } from '@/shared/ui/toast-store';

/** Lo que se va a recibir de una línea de la orden; la cantidad va en la unidad de la línea. */
interface Entry {
  quantity: string;
  lotNumber: string;
  expiresOn: string;
  serials: string;
}

const empty: Entry = { quantity: '', lotNumber: '', expiresOn: '', serials: '' };

const toNumber = (value: string) => (value.trim() === '' ? 0 : Number(value.replace(',', '.')));
// Cantidades de hasta 6 decimales: se suma sin arrastrar el error de coma flotante.
const add = (a: string, b: number | string) => String(Number((toNumber(a) + Number(b)).toFixed(6)));
const serialsOf = (text: string) => text.split(/[\s,;]+/).filter((s) => s !== '');

/**
 * Recepción rápida contra una orden de compra: cada lectura del código de barras suma a su línea la cantidad del empaque
 * leído (unidad o caja). Al emitir, la mercancía entra al inventario con sus lotes, vencimientos y series.
 */
export function QuickReceiptPage() {
  const { t } = useTranslation('purchasing');
  usePageTitle(t('quick.title'));
  const branch = useActiveOrg()?.branch ?? null;
  const { order: orderId } = useSearch({ from: '/app/purchasing/quick-receipt' });
  const navigate = useNavigate();

  const orders = useQuery({
    queryKey: [...pendingReceiptsKey(branch?.id), 'choices'],
    queryFn: ({ signal }) => fetchPendingReceipts(branch?.id, { cursor: null, limit: 100 }, signal),
    enabled: branch !== null,
  });

  if (!branch) return <p className="text-sm text-muted-foreground">{t('quick.noBranch')}</p>;

  const choose = (order: string) => void navigate({ to: '/purchasing/quick-receipt', search: order ? { order } : {} });
  const known = orders.data?.items ?? [];
  return (
    <>
      <PageHeader title={t('quick.title')} description={t('quick.description', { branch: branch.name })} />
      <Card className="mb-4 max-w-xl">
        <Field label={t('quick.order')}>
          {(c) => (
            <NativeSelect {...c} value={orderId ?? ''} onChange={(e) => choose(e.target.value)} disabled={orders.isLoading}>
              <option value="">{t('quick.chooseOrder')}</option>
              {/* La orden pedida por enlace aunque ya no esté en la lista (p. ej., recibida por completo en otra pestaña). */}
              {orderId && !known.some((o) => o.id === orderId) ? <option value={orderId}>{t('quick.linkedOrder')}</option> : null}
              {known.map((o) => (
                <option key={o.id} value={o.id}>
                  {`${o.number ?? '—'} · ${o.supplierName ?? ''}`}
                </option>
              ))}
            </NativeSelect>
          )}
        </Field>
        {orders.isError ? <ErrorState error={orders.error} /> : null}
        {orders.isSuccess && known.length === 0 ? <p className="mt-2 text-sm text-muted-foreground">{t('quick.noOrders')}</p> : null}
      </Card>
      {orderId ? <ReceiptForm key={orderId} orderId={orderId} /> : null}
    </>
  );
}

function ReceiptForm({ orderId }: { orderId: string }) {
  const { t } = useTranslation('purchasing');
  const format = useFormat();
  const receivable = useQuery({ queryKey: receivableKey(orderId), queryFn: ({ signal }) => fetchReceivable(orderId, signal) });
  const receive = useReceiveOrder();
  const [entries, setEntries] = useState<Record<string, Entry>>({});
  const [code, setCode] = useState('');
  const [scanning, setScanning] = useState(false);
  const [scanError, setScanError] = useState<unknown>(null);
  const [lastScan, setLastScan] = useState<string | null>(null);
  const scanInput = useRef<HTMLInputElement>(null);
  const lotInputs = useRef(new Map<string, HTMLInputElement>());
  const serialInputs = useRef(new Map<string, HTMLInputElement>());

  // Lista para escanear en cuanto llegan las líneas de la orden.
  const loaded = receivable.isSuccess;
  useEffect(() => {
    if (loaded) scanInput.current?.focus();
  }, [loaded]);

  const lines = receivable.data ?? [];
  const entry = (lineId: string) => entries[lineId] ?? empty;
  const change = (lineId: string, patch: Partial<Entry>) => setEntries((all) => ({ ...all, [lineId]: { ...(all[lineId] ?? empty), ...patch } }));
  const toReceive: ReceiptLine[] = lines.flatMap((line) => {
    const e = entry(line.lineId);
    if (!(toNumber(e.quantity) > 0)) return [];
    const serials = serialsOf(e.serials);
    return [
      {
        orderLineId: line.lineId,
        quantity: e.quantity.replace(',', '.'),
        lotNumber: e.lotNumber.trim() || null,
        expiresOn: e.expiresOn || null,
        serials: serials.length > 0 ? serials : null,
      },
    ];
  });

  const scan = async () => {
    const value = code.trim();
    if (value === '' || scanning) return;
    setScanning(true);
    setScanError(null);
    try {
      const hit = await scanOrderLine(orderId, value);
      const before = entry(hit.orderLineId);
      change(hit.orderLineId, { quantity: add(before.quantity, hit.quantityPerScan) });
      setLastScan(t('quick.scanned', { quantity: format.quantity(hit.quantityPerScan), unit: hit.unit, product: hit.description }));
      setCode('');
      // Lo que exige el producto se pide al leerlo: el lote (y su vencimiento) o la serie de la unidad.
      const next =
        (hit.tracksLots || hit.tracksExpiry) && before.lotNumber === ''
          ? lotInputs.current.get(hit.orderLineId)
          : hit.tracksSerials
            ? serialInputs.current.get(hit.orderLineId)
            : null;
      (next ?? scanInput.current)?.focus();
    } catch (error) {
      setScanError(error);
      scanInput.current?.select();
    } finally {
      setScanning(false);
    }
  };

  const submit = () => {
    if (toReceive.length === 0 || receive.isPending) return;
    receive.mutate(
      { orderId, lines: toReceive },
      {
        onSuccess: (receipt: PurchaseDocument) => {
          toast({ variant: 'success', title: t('quick.received', { number: receipt.header.number ?? '' }) });
          setEntries({});
          setLastScan(null);
          void receivable.refetch();
          scanInput.current?.focus();
        },
      },
    );
  };

  const onScanKeyDown = (event: KeyboardEvent<HTMLInputElement>) => {
    if (event.key !== 'Enter') return;
    event.preventDefault();
    if (event.ctrlKey || event.metaKey) submit();
    else void scan();
  };

  if (receivable.isLoading) return <Spinner label={t('common:table.loading')} />;
  if (receivable.isError) return <ErrorState error={receivable.error} onRetry={() => void receivable.refetch()} />;

  return (
    <div className="space-y-4">
      <Card className="space-y-2">
        <div className="flex items-center justify-between">
          <label htmlFor="quick-receipt-scan" className="text-sm font-medium">
            {t('quick.scan')}
          </label>
          <span className="text-xs text-muted-foreground">
            <Kbd>Enter</Kbd> {t('quick.scanKey')} · <Kbd>Ctrl</Kbd>+<Kbd>Enter</Kbd> {t('quick.submitKey')}
          </span>
        </div>
        <Input
          id="quick-receipt-scan"
          ref={scanInput}
          autoComplete="off"
          placeholder={t('quick.scanPlaceholder')}
          value={code}
          onChange={(e) => setCode(e.target.value)}
          onKeyDown={onScanKeyDown}
          aria-busy={scanning}
        />
        {lastScan ? (
          <p role="status" className="text-sm text-muted-foreground">
            {lastScan}
          </p>
        ) : null}
        {scanError ? <ErrorState error={scanError} /> : null}
      </Card>

      <Card className="overflow-x-auto">
        <table className="w-full text-sm">
          <caption className="sr-only">{t('quick.lines')}</caption>
          <thead>
            <tr className="text-left text-muted-foreground">
              <th className="p-2">#</th>
              <th className="p-2">{t('quick.product')}</th>
              <th className="p-2 text-right">{t('quick.pending')}</th>
              <th className="p-2">{t('quick.quantity')}</th>
              <th className="p-2">{t('quick.lot')}</th>
              <th className="p-2">{t('quick.expiresOn')}</th>
              <th className="p-2">{t('quick.serials')}</th>
            </tr>
          </thead>
          <tbody>
            {lines.map((line) => (
              <ReceiptRow
                key={line.lineId}
                line={line}
                entry={entry(line.lineId)}
                onChange={(patch) => change(line.lineId, patch)}
                lotRef={(el) => (el ? lotInputs.current.set(line.lineId, el) : lotInputs.current.delete(line.lineId))}
                serialRef={(el) => (el ? serialInputs.current.set(line.lineId, el) : serialInputs.current.delete(line.lineId))}
              />
            ))}
          </tbody>
        </table>
      </Card>

      {receive.error ? <ErrorState error={receive.error} /> : null}
      <div className="flex justify-end">
        <Button onClick={submit} disabled={toReceive.length === 0 || receive.isPending}>
          {receive.isPending ? t('quick.receiving') : t('quick.submit', { count: toReceive.length })}
        </Button>
      </div>
    </div>
  );
}

function ReceiptRow({
  line,
  entry,
  onChange,
  lotRef,
  serialRef,
}: {
  line: ReceivableLine;
  entry: Entry;
  onChange: (patch: Partial<Entry>) => void;
  lotRef: (el: HTMLInputElement | null) => void;
  serialRef: (el: HTMLInputElement | null) => void;
}) {
  const { t } = useTranslation('purchasing');
  const format = useFormat();
  const name = `${line.lineNumber} · ${line.description}`;
  const exceeds = toNumber(entry.quantity) > Number(line.pending);
  const done = Number(line.pending) <= 0;
  return (
    <tr className={`border-t border-border ${done ? 'text-muted-foreground' : ''}`}>
      <td className="p-2 tabular-nums">{line.lineNumber}</td>
      <td className="p-2">{line.description}</td>
      <td className="p-2 text-right tabular-nums">{`${format.quantity(line.pending)} ${line.unit}`}</td>
      <td className="p-2">
        <Input
          aria-label={t('quick.quantityOf', { line: name })}
          inputMode="decimal"
          className="w-24"
          value={entry.quantity}
          disabled={done}
          aria-invalid={exceeds || undefined}
          onChange={(e) => onChange({ quantity: e.target.value })}
        />
        {exceeds ? (
          <p role="alert" className="mt-1 text-xs text-destructive">
            {t('quick.exceeds', { pending: format.quantity(line.pending), unit: line.unit })}
          </p>
        ) : null}
      </td>
      <td className="p-2">
        <Input
          ref={lotRef}
          aria-label={t('quick.lotOf', { line: name })}
          className="w-32"
          value={entry.lotNumber}
          disabled={done}
          onChange={(e) => onChange({ lotNumber: e.target.value })}
        />
      </td>
      <td className="p-2">
        <Input
          type="date"
          aria-label={t('quick.expiresOnOf', { line: name })}
          className="w-40"
          value={entry.expiresOn}
          disabled={done}
          onChange={(e) => onChange({ expiresOn: e.target.value })}
        />
      </td>
      <td className="p-2">
        <Input
          ref={serialRef}
          aria-label={t('quick.serialsOf', { line: name })}
          placeholder={t('quick.serialsPlaceholder')}
          className="w-48"
          value={entry.serials}
          disabled={done}
          onChange={(e) => onChange({ serials: e.target.value })}
        />
      </td>
    </tr>
  );
}
