import { useQuery } from '@tanstack/react-query';
import { Link } from '@tanstack/react-router';
import { Camera, Plus, ScanBarcode } from 'lucide-react';
import { useCallback, useEffect, useMemo, useRef, useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { StatusFilter, WarehouseSelect } from './TransfersPage';
import {
  countsKey,
  fetchCount,
  fetchCounts,
  permissions,
  useCaptureCount,
  useCountAction,
  useCreateCount,
  type Count,
  type CountAction,
  useWarehouses,
} from './api';
import { usePermissions } from '@/shared/auth/me';
import { useFormat } from '@/shared/i18n/useFormat';
import { cn } from '@/shared/lib/cn';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { Button } from '@/shared/ui/button';
import { ConfirmDialog } from '@/shared/ui/confirm-dialog';
import { DataTable } from '@/shared/ui/data-table/DataTable';
import type { DataTableColumn, DataTableQuery } from '@/shared/ui/data-table/types';
import { ErrorState } from '@/shared/ui/ErrorState';
import { CheckboxField, Field } from '@/shared/ui/field';
import { FormDialog, FormShell, TextField } from '@/shared/ui/form-dialog';
import { Input } from '@/shared/ui/input';
import { Badge, Card, PageHeader, Spinner } from '@/shared/ui/misc';
import { toast } from '@/shared/ui/toast-store';

/** Hojas de conteo físico por almacén, ubicación o categoría. */
export function CountsPage() {
  const { t } = useTranslation('inventory');
  usePageTitle(t('counts.title'));
  const can = usePermissions();
  const format = useFormat();
  const warehouses = useWarehouses();
  const [status, setStatus] = useState('');
  const [creating, setCreating] = useState(false);
  const fetchPage = useCallback((query: DataTableQuery, signal: AbortSignal) => fetchCounts(status, query, signal), [status]);
  const columns = useMemo<DataTableColumn<Count>[]>(
    () => [
      {
        id: 'date',
        header: t('counts.countDate'),
        cell: (c) => (
          <Link to="/inventory/counts/$countId" params={{ countId: c.id }} className="font-medium text-primary hover:underline">
            {format.date(c.countDate)}
          </Link>
        ),
        csv: (c) => c.countDate,
      },
      {
        id: 'warehouse',
        header: t('stock.warehouse'),
        cell: (c) => warehouses.find((w) => w.id === c.warehouseId)?.code ?? '—',
        csv: (c) => warehouses.find((w) => w.id === c.warehouseId)?.code ?? null,
      },
      {
        id: 'status',
        header: t('counts.status'),
        cell: (c) => <Badge>{t(`counts.statuses.${c.status}`)}</Badge>,
        csv: (c) => t(`counts.statuses.${c.status}`),
      },
    ],
    [t, format, warehouses],
  );
  return (
    <>
      <PageHeader
        title={t('counts.title')}
        description={t('counts.description')}
        actions={
          can(permissions.countManage) ? (
            <Button onClick={() => setCreating(true)}>
              <Plus aria-hidden />
              {t('counts.new')}
            </Button>
          ) : null
        }
      />
      <StatusFilter value={status} onChange={setStatus} statuses={['counting', 'reconciled', 'adjusted', 'cancelled']} prefix="counts" />
      <DataTable
        key={status}
        caption={t('counts.title')}
        columns={columns}
        queryKey={[...countsKey, 'list', status]}
        fetchPage={fetchPage}
        getRowId={(c) => c.id}
        searchable={false}
        exportFileName={t('counts.exportFileName')}
      />
      <FormDialog open={creating} title={t('counts.new')} description={t('counts.newDescription')} onClose={() => setCreating(false)}>
        <CreateCountForm onDone={() => setCreating(false)} />
      </FormDialog>
    </>
  );
}

function CreateCountForm({ onDone }: { onDone: () => void }) {
  const { t } = useTranslation('inventory');
  const warehouses = useWarehouses().filter((w) => w.isActive);
  const create = useCreateCount();
  const [warehouseId, setWarehouseId] = useState('');
  const [notes, setNotes] = useState('');
  return (
    <FormShell
      error={create.error}
      disabled={!warehouseId || create.isPending}
      onSubmit={() =>
        create.mutate(
          { warehouseId, locationId: null, categoryId: null, countDate: null, notes: notes.trim() || null },
          {
            onSuccess: (count) => {
              toast({ variant: 'success', title: t('counts.created', { lines: count.lines.length }) });
              onDone();
            },
          },
        )
      }
    >
      <WarehouseSelect label={t('stock.warehouse')} value={warehouseId} onChange={setWarehouseId} warehouses={warehouses} />
      <TextField label={t('common.notes')} value={notes} onChange={setNotes} maxLength={500} />
    </FormShell>
  );
}

/** La hoja de un conteo: captura con lector de código de barras (o la cámara del móvil), diferencias y ajuste. */
export function CountPage({ countId }: { countId: string }) {
  const { t } = useTranslation('inventory');
  const format = useFormat();
  const can = usePermissions();
  usePageTitle(t('counts.sheet'));
  const count = useQuery({ queryKey: [...countsKey, countId], queryFn: ({ signal }) => fetchCount(countId, signal) });
  const action = useCountAction(countId);
  const [confirming, setConfirming] = useState<CountAction | null>(null);
  const [uncountedAsZero, setUncountedAsZero] = useState(false);
  if (count.isPending) return <Spinner label={t('common:table.loading')} />;
  if (count.isError) return <ErrorState error={count.error} onRetry={() => void count.refetch()} />;
  const sheet = count.data;
  const manage = can(permissions.countManage);
  const run = (which: CountAction) =>
    action.mutate({ action: which, uncountedAsZero }, { onSuccess: () => toast({ variant: 'success', title: t(`counts.done.${which}`) }) });

  return (
    <>
      <PageHeader
        title={t('counts.sheetOf', { date: format.date(sheet.countDate) })}
        description={t(`counts.statuses.${sheet.status}`)}
        actions={
          manage ? (
            <div className="flex flex-wrap gap-2">
              {sheet.status === 'counting' ? (
                <>
                  <Button onClick={() => setConfirming('reconcile')}>{t('counts.reconcile')}</Button>
                  <Button variant="outline" onClick={() => setConfirming('cancel')}>
                    {t('counts.cancel')}
                  </Button>
                </>
              ) : null}
              {sheet.status === 'reconciled' ? (
                <>
                  <Button onClick={() => setConfirming('adjust')}>{t('counts.adjust')}</Button>
                  <Button variant="outline" onClick={() => run('reopen')}>
                    {t('counts.reopen')}
                  </Button>
                </>
              ) : null}
            </div>
          ) : null
        }
      />
      {action.error ? <ErrorState error={action.error} /> : null}
      {sheet.status === 'counting' && can(permissions.countCapture) ? <Capture countId={countId} /> : null}
      <Card className="overflow-x-auto">
        <table className="w-full text-sm">
          <caption className="sr-only">{t('counts.sheet')}</caption>
          <thead className="border-b border-border text-left">
            <tr>
              <th scope="col" className="py-2 pr-4 font-medium">{t('stock.sku')}</th>
              <th scope="col" className="py-2 pr-4 font-medium">{t('stock.product')}</th>
              <th scope="col" className="py-2 pr-4 font-medium">{t('stock.location')}</th>
              <th scope="col" className="py-2 pr-4 font-medium">{t('stock.lot')}</th>
              <th scope="col" className="py-2 pr-4 text-right font-medium">{t('counts.theoretical')}</th>
              <th scope="col" className="py-2 pr-4 text-right font-medium">{t('counts.counted')}</th>
              <th scope="col" className="py-2 pr-4 text-right font-medium">{t('counts.difference')}</th>
            </tr>
          </thead>
          <tbody>
            {sheet.lines.map((line) => {
              const difference = line.counted === null ? null : Number(line.counted) - Number(line.theoretical);
              return (
                <tr key={line.id} className="border-b border-border last:border-0">
                  <td className="py-2 pr-4 font-mono text-xs">{line.sku}</td>
                  <td className="py-2 pr-4">{line.productName}</td>
                  <td className="py-2 pr-4">{line.locationCode ?? '—'}</td>
                  <td className="py-2 pr-4">{line.lotNumber ?? '—'}</td>
                  <td className="py-2 pr-4 text-right">{format.quantity(line.theoretical)}</td>
                  <td className="py-2 pr-4 text-right">{line.counted === null ? <span className="text-muted-foreground">{t('counts.notCounted')}</span> : format.quantity(line.counted)}</td>
                  <td className={cn('py-2 pr-4 text-right font-medium', difference !== null && difference !== 0 && 'text-destructive')}>
                    {difference === null ? '—' : format.quantity(difference)}
                  </td>
                </tr>
              );
            })}
          </tbody>
        </table>
      </Card>
      <ConfirmDialog
        open={confirming !== null}
        onOpenChange={(open) => !open && setConfirming(null)}
        title={confirming ? t(`counts.${confirming}`) : ''}
        description={
          confirming === 'reconcile' ? (
            <>
              <span className="mb-3 block">{t('counts.reconcileDescription')}</span>
              <CheckboxField label={t('counts.uncountedAsZero')} help={t('counts.uncountedAsZeroHelp')} checked={uncountedAsZero} onChange={setUncountedAsZero} />
            </>
          ) : confirming ? (
            t(`counts.${confirming}Description`)
          ) : (
            ''
          )
        }
        confirmLabel={confirming ? t(`counts.${confirming}`) : ''}
        destructive={confirming === 'cancel'}
        onConfirm={() => confirming && run(confirming)}
      />
    </>
  );
}

/** Lo mínimo del BarcodeDetector del navegador (Chrome en Android, entre otros); donde no existe, sirve el lector USB/Bluetooth. */
interface BarcodeDetectorLike {
  detect(source: HTMLVideoElement): Promise<{ rawValue: string }[]>;
}
type BarcodeDetectorCtor = new (options?: { formats?: string[] }) => BarcodeDetectorLike;
const barcodeDetector = (): BarcodeDetectorCtor | undefined => (globalThis as { BarcodeDetector?: BarcodeDetectorCtor }).BarcodeDetector;

function Capture({ countId }: { countId: string }) {
  const { t } = useTranslation('inventory');
  const format = useFormat();
  const capture = useCaptureCount(countId);
  const [barcode, setBarcode] = useState('');
  const [quantity, setQuantity] = useState('1');
  const [replace, setReplace] = useState(false);
  const [scanning, setScanning] = useState(false);
  const [last, setLast] = useState<string | null>(null);
  const input = useRef<HTMLInputElement>(null);
  // Listo para el lector: lo que escanea cae en el campo sin tocar la pantalla.
  useEffect(() => input.current?.focus(), []);

  const send = useCallback(
    (code: string) => {
      if (!code.trim() || !(Number(quantity) >= 0)) return;
      capture.mutate(
        { barcode: code.trim(), productId: null, locationId: null, lotNumber: null, quantity, unit: null, replace },
        {
          onSuccess: (line) => {
            setLast(t('counts.captured', { sku: line.sku, name: line.productName, counted: format.quantity(line.counted) }));
            setBarcode('');
            input.current?.focus();
          },
        },
      );
    },
    [capture, quantity, replace, t, format],
  );

  // Un lector de código de barras escribe el código y Enter: el formulario se envía solo.
  const submit = (event: FormEvent) => {
    event.preventDefault();
    send(barcode);
  };

  return (
    <Card aria-label={t('counts.capture')} className="mb-6">
      <h2 className="mb-1 flex items-center gap-2 font-semibold">
        <ScanBarcode aria-hidden className="size-4" />
        {t('counts.capture')}
      </h2>
      <p className="mb-4 text-sm text-muted-foreground">{t('counts.captureHelp')}</p>
      <form noValidate onSubmit={submit} className="grid items-end gap-3 sm:grid-cols-[1fr_8rem_auto_auto]">
        <Field label={t('counts.barcode')}>
          {(c) => (
            <Input {...c} ref={input} autoComplete="off" inputMode="text" value={barcode} onChange={(e) => setBarcode(e.target.value)} />
          )}
        </Field>
        <TextField label={t('counts.quantity')} type="number" min={0} step="any" value={quantity} onChange={setQuantity} />
        <Button type="submit" disabled={!barcode.trim() || capture.isPending}>
          {t('counts.add')}
        </Button>
        {barcodeDetector() ? (
          <Button variant="outline" onClick={() => setScanning((s) => !s)} aria-pressed={scanning}>
            <Camera aria-hidden />
            {t('counts.camera')}
          </Button>
        ) : null}
      </form>
      <div className="mt-3">
        <CheckboxField label={t('counts.replace')} help={t('counts.replaceHelp')} checked={replace} onChange={setReplace} />
      </div>
      {scanning ? <CameraScanner onCode={(code) => send(code)} /> : null}
      {capture.error ? <ErrorState error={capture.error} /> : null}
      {last ? (
        <p role="status" className="mt-3 text-sm font-medium">
          {last}
        </p>
      ) : null}
    </Card>
  );
}

function CameraScanner({ onCode }: { onCode: (code: string) => void }) {
  const { t } = useTranslation('inventory');
  const video = useRef<HTMLVideoElement>(null);
  const [error, setError] = useState(false);
  const latest = useRef(onCode);
  useEffect(() => {
    latest.current = onCode;
  }, [onCode]);

  useEffect(() => {
    const Detector = barcodeDetector();
    if (!Detector || !navigator.mediaDevices?.getUserMedia) return undefined;
    let stream: MediaStream | null = null;
    let timer: number | undefined;
    let lastCode = '';
    let stopped = false;
    const detector = new Detector();
    void (async () => {
      try {
        stream = await navigator.mediaDevices.getUserMedia({ video: { facingMode: 'environment' } });
        if (stopped || !video.current) return;
        video.current.srcObject = stream;
        await video.current.play();
        // El mismo código frente a la cámara se cuenta una vez; para sumar otro, se retira y se vuelve a mostrar.
        timer = window.setInterval(() => {
          if (!video.current) return;
          void detector.detect(video.current).then((codes) => {
            const code = codes[0]?.rawValue ?? '';
            if (code && code !== lastCode) latest.current(code);
            lastCode = code;
          });
        }, 400);
      } catch {
        setError(true);
      }
    })();
    return () => {
      stopped = true;
      window.clearInterval(timer);
      stream?.getTracks().forEach((track) => track.stop());
    };
  }, []);

  return error ? (
    <p className="mt-3 text-sm text-destructive">{t('counts.cameraError')}</p>
  ) : (
    <video ref={video} aria-label={t('counts.camera')} muted playsInline className="mt-3 max-h-64 w-full rounded-md bg-black object-contain" />
  );
}
