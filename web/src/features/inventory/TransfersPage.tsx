import { Link } from '@tanstack/react-router';
import { CircleAlert, Plus, Trash2 } from 'lucide-react';
import { useCallback, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import {
  fetchStockable,
  fetchTransfers,
  permissions,
  transfersKey,
  useCloseTransfer,
  useDispatchTransfer,
  useReceiveTransfer,
  type Transfer,
  useWarehouses,
} from './api';
import { productsKey, useUnitName } from '@/features/catalog/api';
import { permissions as organizationPermissions } from '@/features/organization/api';
import { usePermissions } from '@/shared/auth/me';
import { useFormat } from '@/shared/i18n/useFormat';
import { useOrgContext } from '@/shared/layout/org';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { Button } from '@/shared/ui/button';
import { DataTable } from '@/shared/ui/data-table/DataTable';
import type { DataTableColumn, DataTableQuery } from '@/shared/ui/data-table/types';
import { Field } from '@/shared/ui/field';
import { FormDialog, FormShell, TextField } from '@/shared/ui/form-dialog';
import { Input, NativeSelect } from '@/shared/ui/input';
import { Badge, PageHeader } from '@/shared/ui/misc';
import { SearchSelect, type Choice } from '@/shared/ui/search-select';
import { toast } from '@/shared/ui/toast-store';

type ProductChoice = Choice & { unit?: string };

/** Transferencias en dos pasos: salen al almacén de tránsito y llegan al destino, en una o varias recepciones. */
export function TransfersPage() {
  const { t } = useTranslation('inventory');
  usePageTitle(t('transfers.title'));
  const can = usePermissions();
  const format = useFormat();
  const warehouses = useWarehouses();
  const warehouse = useCallback((id: string) => warehouses.find((w) => w.id === id)?.code ?? '—', [warehouses]);
  const [status, setStatus] = useState('');
  const [dispatching, setDispatching] = useState(false);
  const [receiving, setReceiving] = useState<Transfer | null>(null);
  const [closing, setClosing] = useState<Transfer | null>(null);
  const fetchPage = useCallback((query: DataTableQuery, signal: AbortSignal) => fetchTransfers(status, query, signal), [status]);

  const columns = useMemo<DataTableColumn<Transfer>[]>(
    () => [
      { id: 'date', header: t('transfers.dispatchDate'), cell: (x) => format.date(x.dispatchDate), csv: (x) => x.dispatchDate },
      { id: 'origin', header: t('transfers.origin'), cell: (x) => warehouse(x.originWarehouseId), csv: (x) => warehouse(x.originWarehouseId) },
      {
        id: 'destination',
        header: t('transfers.destination'),
        cell: (x) => warehouse(x.destinationWarehouseId),
        csv: (x) => warehouse(x.destinationWarehouseId),
      },
      {
        id: 'status',
        header: t('transfers.status'),
        cell: (x) => <Badge>{t(`transfers.statuses.${x.status}`)}</Badge>,
        csv: (x) => t(`transfers.statuses.${x.status}`),
      },
      {
        id: 'pending',
        header: t('transfers.pending'),
        align: 'end',
        cell: (x) => format.quantity(x.lines.reduce((sum, l) => sum + Number(l.pending), 0)),
        csv: (x) => ({ decimal: String(x.lines.reduce((sum, l) => sum + Number(l.pending), 0)) }),
      },
      {
        id: 'actions',
        header: t('transfers.actions'),
        cell: (x) =>
          ['in_transit', 'partially_received'].includes(x.status) && can(permissions.transferReceive) ? (
            <div className="flex gap-2">
              <Button size="sm" onClick={() => setReceiving(x)}>
                {t('transfers.receive')}
              </Button>
              <Button size="sm" variant="outline" onClick={() => setClosing(x)}>
                {t('transfers.close')}
              </Button>
            </div>
          ) : null,
        csv: () => null,
      },
    ],
    [t, format, warehouse, can],
  );

  return (
    <>
      <PageHeader
        title={t('transfers.title')}
        description={t('transfers.description')}
        actions={
          can(permissions.transferDispatch) ? (
            <Button onClick={() => setDispatching(true)}>
              <Plus aria-hidden />
              {t('transfers.new')}
            </Button>
          ) : null
        }
      />
      <StatusFilter value={status} onChange={setStatus} statuses={['in_transit', 'partially_received', 'closing', 'received', 'closed']} prefix="transfers" />
      <DataTable
        key={status}
        caption={t('transfers.title')}
        columns={columns}
        queryKey={[...transfersKey, status]}
        fetchPage={fetchPage}
        getRowId={(x) => x.id}
        searchable={false}
        exportFileName={t('transfers.exportFileName')}
      />
      <FormDialog open={dispatching} title={t('transfers.new')} description={t('transfers.newDescription')} onClose={() => setDispatching(false)}>
        <DispatchForm onDone={() => setDispatching(false)} />
      </FormDialog>
      <FormDialog open={receiving !== null} title={t('transfers.receive')} description={t('transfers.receiveDescription')} onClose={() => setReceiving(null)}>
        {receiving ? <ReceiveForm transfer={receiving} onDone={() => setReceiving(null)} /> : null}
      </FormDialog>
      <FormDialog open={closing !== null} title={t('transfers.close')} description={t('transfers.closeDescription')} onClose={() => setClosing(null)}>
        {closing ? <CloseForm transfer={closing} onDone={() => setClosing(null)} /> : null}
      </FormDialog>
    </>
  );
}

export function StatusFilter({
  value,
  onChange,
  statuses,
  prefix,
}: {
  value: string;
  onChange: (value: string) => void;
  statuses: string[];
  prefix: string;
}) {
  const { t } = useTranslation('inventory');
  return (
    <div className="mb-4 max-w-xs">
      <Field label={t('common.status')}>
        {(c) => (
          <NativeSelect {...c} value={value} onChange={(e) => onChange(e.target.value)}>
            <option value="">{t('common.allStatuses')}</option>
            {statuses.map((s) => (
              <option key={s} value={s}>
                {t(`${prefix}.statuses.${s}`)}
              </option>
            ))}
          </NativeSelect>
        )}
      </Field>
    </div>
  );
}

interface DraftLine {
  key: string;
  product: ProductChoice | null;
  quantity: string;
}

const newLine = (): DraftLine => ({ key: crypto.randomUUID(), product: null, quantity: '' });

function DispatchForm({ onDone }: { onDone: () => void }) {
  const { t } = useTranslation('inventory');
  const unitName = useUnitName();
  const can = usePermissions();
  const context = useOrgContext().data;
  const active = useWarehouses().filter((w) => w.isActive);
  // El tránsito no es un lugar físico: no se despacha desde él ni hacia él.
  const warehouses = active.filter((w) => w.type !== 'transit');
  const dispatch = useDispatchTransfer();
  const [origin, setOrigin] = useState('');
  const [chosenTransit, setChosenTransit] = useState('');
  const companyOf = (id: string) => {
    const branchId = active.find((w) => w.id === id)?.branchId;
    return context?.branches.find((b) => b.id === branchId)?.companyId;
  };
  const company = origin ? companyOf(origin) : undefined;
  const companyName = context?.companies.find((c) => c.id === company)?.legalName ?? '';
  // Solo los que el usuario alcanza: si no ve ninguno, avisa pero deja que el servidor decida.
  const transits = company ? active.filter((w) => w.type === 'transit' && companyOf(w.id) === company) : [];
  const transit = transits.length === 1 ? transits[0]!.id : transits.some((w) => w.id === chosenTransit) ? chosenTransit : '';
  const [destination, setDestination] = useState('');
  const [notes, setNotes] = useState('');
  const [lines, setLines] = useState<DraftLine[]>([newLine()]);
  const ready = origin && destination && origin !== destination && (transits.length < 2 || transit) && lines.every((l) => l.product && Number(l.quantity) > 0);
  const change = (key: string, patch: Partial<DraftLine>) => setLines((all) => all.map((l) => (l.key === key ? { ...l, ...patch } : l)));
  return (
    <FormShell
      error={dispatch.error}
      disabled={!ready || dispatch.isPending}
      onSubmit={() =>
        dispatch.mutate(
          {
            originWarehouseId: origin,
            destinationWarehouseId: destination,
            transitWarehouseId: transit || null,
            dispatchDate: null,
            notes: notes.trim() || null,
            lines: lines.map((l) => ({
              productId: l.product!.id, fromLocationId: null, toLocationId: null, lotNumber: null, quantity: l.quantity, unit: l.product!.unit ?? 'unit',
            })),
          },
          {
            onSuccess: () => {
              toast({ variant: 'success', title: t('transfers.dispatched') });
              onDone();
            },
          },
        )
      }
    >
      <div className="grid gap-4 sm:grid-cols-2">
        <WarehouseSelect label={t('transfers.origin')} value={origin} onChange={setOrigin} warehouses={warehouses} />
        <WarehouseSelect label={t('transfers.destination')} value={destination} onChange={setDestination} warehouses={warehouses} />
      </div>
      {company && transits.length === 0 ? (
        <div role="alert" className="flex gap-3 rounded-md border border-destructive/40 bg-destructive/5 p-3 text-sm">
          <CircleAlert className="mt-0.5 size-4 shrink-0 text-destructive" aria-hidden />
          <div className="space-y-1">
            <p>{t('transfers.noTransit', { company: companyName })}</p>
            {can(organizationPermissions.structureRead) ? (
              <Link to="/admin/warehouses" className="font-medium text-primary hover:underline">
                {t('transfers.goToWarehouses')}
              </Link>
            ) : null}
          </div>
        </div>
      ) : null}
      {transits.length === 1 ? (
        <p className="text-sm text-muted-foreground">{t('transfers.transitVia', { warehouse: `${transits[0]!.code} — ${transits[0]!.name}` })}</p>
      ) : null}
      {transits.length > 1 ? (
        <Field label={t('transfers.transit')}>
          {(c) => (
            <NativeSelect {...c} value={transit} onChange={(e) => setChosenTransit(e.target.value)}>
              <option value="">{t('transfers.chooseTransit')}</option>
              {transits.map((w) => (
                <option key={w.id} value={w.id}>
                  {w.code} — {w.name}
                </option>
              ))}
            </NativeSelect>
          )}
        </Field>
      ) : null}
      {lines.map((line, i) => (
        <div key={line.key} className="grid items-end gap-2 sm:grid-cols-[1fr_8rem_auto]">
          <SearchSelect
            label={t('transfers.lineProduct', { n: i + 1 })}
            searchLabel={t('stock.searchProduct')}
            emptyOption={t('kardex.chooseProduct')}
            queryKey={[...productsKey, 'stockable']}
            fetchPage={fetchStockable}
            value={line.product}
            onChange={(product) => change(line.key, { product })}
          />
          <TextField
            label={line.product?.unit ? `${t('transfers.quantity')} (${unitName(line.product.unit)})` : t('transfers.quantity')}
            type="number"
            min={0}
            step="any"
            value={line.quantity}
            onChange={(quantity) => change(line.key, { quantity })}
          />
          <Button
            variant="ghost"
            size="icon"
            aria-label={t('transfers.removeLine')}
            disabled={lines.length === 1}
            onClick={() => setLines((all) => all.filter((l) => l.key !== line.key))}
          >
            <Trash2 aria-hidden />
          </Button>
        </div>
      ))}
      <Button variant="outline" size="sm" onClick={() => setLines((all) => [...all, newLine()])}>
        <Plus aria-hidden />
        {t('transfers.addLine')}
      </Button>
      <TextField label={t('common.notes')} value={notes} onChange={setNotes} maxLength={500} />
    </FormShell>
  );
}

export function WarehouseSelect({
  label,
  value,
  onChange,
  warehouses,
}: {
  label: string;
  value: string;
  onChange: (value: string) => void;
  warehouses: { id: string; code: string; name: string }[];
}) {
  const { t } = useTranslation('inventory');
  return (
    <Field label={label}>
      {(c) => (
        <NativeSelect {...c} value={value} onChange={(e) => onChange(e.target.value)}>
          <option value="">{t('kardex.chooseWarehouse')}</option>
          {warehouses.map((w) => (
            <option key={w.id} value={w.id}>{`${w.code} · ${w.name}`}</option>
          ))}
        </NativeSelect>
      )}
    </Field>
  );
}

function ReceiveForm({ transfer, onDone }: { transfer: Transfer; onDone: () => void }) {
  const { t } = useTranslation('inventory');
  const format = useFormat();
  const receive = useReceiveTransfer();
  const pending = transfer.lines.filter((l) => Number(l.pending) > 0);
  const [quantities, setQuantities] = useState<Record<string, string>>(() => Object.fromEntries(pending.map((l) => [l.id, String(Number(l.pending))])));
  const chosen = pending.filter((l) => Number(quantities[l.id] ?? 0) > 0);
  return (
    <FormShell
      error={receive.error}
      disabled={chosen.length === 0 || receive.isPending}
      onSubmit={() =>
        receive.mutate(
          {
            id: transfer.id,
            postingDate: null,
            rowVersion: transfer.rowVersion,
            lines: chosen.map((l) => ({ lineId: l.id, quantity: quantities[l.id]! })),
          },
          {
            onSuccess: () => {
              toast({ variant: 'success', title: t('transfers.received') });
              onDone();
            },
          },
        )
      }
    >
      {pending.map((line) => (
        <Field key={line.id} label={t('transfers.receiveLine', { n: line.lineNo, pending: format.quantity(line.pending) })}>
          {(c) => (
            <Input
              {...c}
              type="number"
              min={0}
              step="any"
              value={quantities[line.id] ?? ''}
              onChange={(e) => setQuantities((q) => ({ ...q, [line.id]: e.target.value }))}
            />
          )}
        </Field>
      ))}
    </FormShell>
  );
}

function CloseForm({ transfer, onDone }: { transfer: Transfer; onDone: () => void }) {
  const { t } = useTranslation('inventory');
  const close = useCloseTransfer();
  const [notes, setNotes] = useState('');
  return (
    <FormShell
      error={close.error}
      disabled={close.isPending}
      onSubmit={() =>
        close.mutate(
          { id: transfer.id, notes: notes.trim() || null, rowVersion: transfer.rowVersion },
          {
            onSuccess: () => {
              toast({ variant: 'success', title: t('transfers.closingRequested') });
              onDone();
            },
          },
        )
      }
    >
      <TextField label={t('common.notes')} value={notes} onChange={setNotes} maxLength={500} />
    </FormShell>
  );
}
