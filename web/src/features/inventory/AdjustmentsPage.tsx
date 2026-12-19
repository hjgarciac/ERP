import { Plus, Trash2 } from 'lucide-react';
import { useCallback, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { StatusFilter, WarehouseSelect } from './TransfersPage';
import {
  adjustmentReasons,
  adjustmentsKey,
  fetchAdjustments,
  fetchStockable,
  permissions,
  useCreateAdjustment,
  useReviewAdjustment,
  type Adjustment,
  useWarehouses,
} from './api';
import { productsKey, useUnitName } from '@/features/catalog/api';
import { usePermissions } from '@/shared/auth/me';
import { useFormat } from '@/shared/i18n/useFormat';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { Button } from '@/shared/ui/button';
import { DataTable } from '@/shared/ui/data-table/DataTable';
import type { DataTableColumn, DataTableQuery } from '@/shared/ui/data-table/types';
import { Field } from '@/shared/ui/field';
import { FormDialog, FormShell, TextField } from '@/shared/ui/form-dialog';
import { NativeSelect } from '@/shared/ui/input';
import { Badge, PageHeader } from '@/shared/ui/misc';
import { SearchSelect, type Choice } from '@/shared/ui/search-select';
import { toast } from '@/shared/ui/toast-store';

type ProductChoice = Choice & { unit?: string; tracksLots?: boolean; tracksExpiry?: boolean };

/** Ajustes con motivo; si la empresa lo pide, esperan a que otra persona los apruebe. */
export function AdjustmentsPage() {
  const { t } = useTranslation('inventory');
  usePageTitle(t('adjustments.title'));
  const can = usePermissions();
  const format = useFormat();
  const warehouses = useWarehouses();
  const [status, setStatus] = useState('');
  const [creating, setCreating] = useState(false);
  const [rejecting, setRejecting] = useState<Adjustment | null>(null);
  const review = useReviewAdjustment();
  const fetchPage = useCallback((query: DataTableQuery, signal: AbortSignal) => fetchAdjustments(status, query, signal), [status]);

  const columns = useMemo<DataTableColumn<Adjustment>[]>(
    () => [
      { id: 'date', header: t('adjustments.postingDate'), cell: (a) => format.date(a.postingDate), csv: (a) => a.postingDate },
      {
        id: 'warehouse',
        header: t('stock.warehouse'),
        cell: (a) => warehouses.find((w) => w.id === a.warehouseId)?.code ?? '—',
        csv: (a) => warehouses.find((w) => w.id === a.warehouseId)?.code ?? null,
      },
      { id: 'reason', header: t('adjustments.reason'), cell: (a) => t(`adjustments.reasons.${a.reason}`), csv: (a) => t(`adjustments.reasons.${a.reason}`) },
      { id: 'lines', header: t('adjustments.lines'), align: 'end', cell: (a) => a.lines.length, csv: (a) => String(a.lines.length) },
      {
        id: 'value',
        header: t('adjustments.value'),
        align: 'end',
        cell: (a) => (a.postedValue === null ? '—' : format.number(a.postedValue, { maximumFractionDigits: 2 })),
        csv: (a) => ({ decimal: a.postedValue === null ? '' : String(a.postedValue) }),
      },
      {
        id: 'status',
        header: t('adjustments.status'),
        cell: (a) => <Badge>{t(`adjustments.statuses.${a.status}`)}</Badge>,
        csv: (a) => t(`adjustments.statuses.${a.status}`),
      },
      {
        id: 'actions',
        header: t('adjustments.actions'),
        cell: (a) =>
          a.status === 'pending_approval' && can(permissions.adjustmentApprove) ? (
            <div className="flex gap-2">
              <Button
                size="sm"
                disabled={review.isPending}
                onClick={() =>
                  review.mutate(
                    { id: a.id, action: 'approve', rowVersion: a.rowVersion },
                    { onSuccess: () => toast({ variant: 'success', title: t('adjustments.approved') }) },
                  )
                }
              >
                {t('adjustments.approve')}
              </Button>
              <Button size="sm" variant="outline" onClick={() => setRejecting(a)}>
                {t('adjustments.reject')}
              </Button>
            </div>
          ) : null,
        csv: () => null,
      },
    ],
    [t, format, warehouses, can, review],
  );

  return (
    <>
      <PageHeader
        title={t('adjustments.title')}
        description={t('adjustments.description')}
        actions={
          can(permissions.adjustmentCreate) ? (
            <Button onClick={() => setCreating(true)}>
              <Plus aria-hidden />
              {t('adjustments.new')}
            </Button>
          ) : null
        }
      />
      <StatusFilter value={status} onChange={setStatus} statuses={['pending_approval', 'posted', 'rejected']} prefix="adjustments" />
      <DataTable
        key={status}
        caption={t('adjustments.title')}
        columns={columns}
        queryKey={[...adjustmentsKey, status]}
        fetchPage={fetchPage}
        getRowId={(a) => a.id}
        searchable={false}
        exportFileName={t('adjustments.exportFileName')}
      />
      <FormDialog open={creating} wide title={t('adjustments.new')} description={t('adjustments.newDescription')} onClose={() => setCreating(false)}>
        <AdjustmentForm onDone={() => setCreating(false)} />
      </FormDialog>
      <FormDialog open={rejecting !== null} title={t('adjustments.reject')} description={t('adjustments.rejectDescription')} onClose={() => setRejecting(null)}>
        {rejecting ? <RejectForm adjustment={rejecting} onDone={() => setRejecting(null)} /> : null}
      </FormDialog>
    </>
  );
}

interface DraftLine {
  key: string;
  product: ProductChoice | null;
  quantity: string;
  unitCost: string;
  lotNumber: string;
  expiresOn: string;
}

const newLine = (): DraftLine => ({ key: crypto.randomUUID(), product: null, quantity: '', unitCost: '', lotNumber: '', expiresOn: '' });

/** El lote se pide si el producto lo maneja; el vencimiento, además, solo en una entrada de un producto que lo controla. */
const asksLot = (line: DraftLine) => line.product?.tracksLots === true;
const asksExpiry = (line: DraftLine) => asksLot(line) && line.product?.tracksExpiry === true && Number(line.quantity) > 0;

function AdjustmentForm({ onDone }: { onDone: () => void }) {
  const { t } = useTranslation('inventory');
  const unitName = useUnitName();
  const warehouses = useWarehouses().filter((w) => w.isActive);
  const create = useCreateAdjustment();
  const [warehouseId, setWarehouseId] = useState('');
  const [reason, setReason] = useState<string>('correction');
  const [notes, setNotes] = useState('');
  const [lines, setLines] = useState<DraftLine[]>([newLine()]);
  const ready =
    warehouseId &&
    lines.every((l) => l.product && Number(l.quantity) !== 0 && l.quantity.trim() !== '' && (!asksLot(l) || l.lotNumber.trim() !== ''));
  const change = (key: string, patch: Partial<DraftLine>) => setLines((all) => all.map((l) => (l.key === key ? { ...l, ...patch } : l)));
  return (
    <FormShell
      error={create.error}
      disabled={!ready || create.isPending}
      onSubmit={() =>
        create.mutate(
          {
            warehouseId,
            reason,
            notes: notes.trim() || null,
            postingDate: null,
            lines: lines.map((l) => ({
              productId: l.product!.id,
              locationId: null,
              lotNumber: asksLot(l) ? l.lotNumber.trim() : null,
              expiresOn: asksExpiry(l) && l.expiresOn ? l.expiresOn : null,
              quantity: l.quantity,
              unit: l.product!.unit ?? 'unit',
              unitCost: l.unitCost.trim() ? l.unitCost : null,
            })),
          },
          {
            onSuccess: (adjustment) => {
              toast({
                variant: 'success',
                title: t(adjustment.status === 'posted' ? 'adjustments.posted' : 'adjustments.awaitingApproval'),
              });
              onDone();
            },
          },
        )
      }
    >
      <div className="grid gap-4 sm:grid-cols-2">
        <WarehouseSelect label={t('stock.warehouse')} value={warehouseId} onChange={setWarehouseId} warehouses={warehouses} />
        <Field label={t('adjustments.reason')}>
          {(c) => (
            <NativeSelect {...c} value={reason} onChange={(e) => setReason(e.target.value)}>
              {adjustmentReasons.map((r) => (
                <option key={r} value={r}>
                  {t(`adjustments.reasons.${r}`)}
                </option>
              ))}
            </NativeSelect>
          )}
        </Field>
      </div>
      {lines.map((line, i) => (
        <div
          key={line.key}
          className="grid items-start gap-3 rounded-md border border-border p-3 sm:grid-cols-[minmax(0,2fr)_minmax(0,1fr)_minmax(0,1fr)_auto]"
        >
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
            label={line.product?.unit ? `${t('adjustments.quantity')} (${unitName(line.product.unit)})` : t('adjustments.quantity')}
            help={t('adjustments.quantityHelp')}
            type="number"
            step="any"
            value={line.quantity}
            onChange={(quantity) => change(line.key, { quantity })}
          />
          <TextField
            label={t('adjustments.unitCost')}
            help={t('adjustments.unitCostHelp')}
            type="number"
            min={0}
            step="any"
            value={line.unitCost}
            onChange={(unitCost) => change(line.key, { unitCost })}
          />
          <Button
            variant="ghost"
            size="icon"
            className="sm:mt-6"
            aria-label={t('transfers.removeLine')}
            disabled={lines.length === 1}
            onClick={() => setLines((all) => all.filter((l) => l.key !== line.key))}
          >
            <Trash2 aria-hidden />
          </Button>
          {asksLot(line) ? (
            <div className="grid gap-3 sm:col-span-3 sm:grid-cols-[minmax(0,2fr)_minmax(0,1fr)]">
              <TextField
                label={t('adjustments.lot')}
                help={t('adjustments.lotHelp')}
                required
                maxLength={60}
                value={line.lotNumber}
                onChange={(lotNumber) => change(line.key, { lotNumber })}
              />
              {asksExpiry(line) ? (
                <TextField
                  label={t('adjustments.expiresOn')}
                  help={t('adjustments.expiresOnHelp')}
                  type="date"
                  value={line.expiresOn}
                  onChange={(expiresOn) => change(line.key, { expiresOn })}
                />
              ) : null}
            </div>
          ) : null}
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

function RejectForm({ adjustment, onDone }: { adjustment: Adjustment; onDone: () => void }) {
  const { t } = useTranslation('inventory');
  const review = useReviewAdjustment();
  const [reason, setReason] = useState('');
  return (
    <FormShell
      error={review.error}
      disabled={!reason.trim() || review.isPending}
      onSubmit={() =>
        review.mutate(
          { id: adjustment.id, action: 'reject', reason: reason.trim(), rowVersion: adjustment.rowVersion },
          {
            onSuccess: () => {
              toast({ variant: 'success', title: t('adjustments.rejected') });
              onDone();
            },
          },
        )
      }
    >
      <TextField label={t('adjustments.rejectionReason')} value={reason} onChange={setReason} required maxLength={500} />
    </FormShell>
  );
}
