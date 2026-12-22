import { useQuery } from '@tanstack/react-query';
import { Plus, Trash2 } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import {
  dispositions,
  documentsKey,
  fetchReceivable,
  fetchReturnable,
  useCreateCreditNote,
  useCreateDebitNote,
  useCreateReturn,
  useVoidSalesDocument,
  type Disposition,
  type LinkedLine,
  type SalesDocument,
  type SalesKind,
  type SalesLine,
} from './api';
import { useTaxCategories } from '@/features/catalog/api';
import { useWarehouses } from '@/features/inventory/api';
import { useFormat } from '@/shared/i18n/useFormat';
import { Button } from '@/shared/ui/button';
import { ErrorState } from '@/shared/ui/ErrorState';
import { FormShell, TextField } from '@/shared/ui/form-dialog';
import { Input, NativeSelect } from '@/shared/ui/input';
import { Spinner } from '@/shared/ui/misc';

const reasonMaxLength = 500;

/** Lo pendiente (en unidad base) expresado en la unidad de la línea, que es en la que se piden las cantidades. */
const inUnit = (line: SalesLine, quantityBase: number) => {
  const factor = Number(line.quantityBase) === 0 ? 1 : Number(line.quantity) / Number(line.quantityBase);
  return Math.round(quantityBase * factor * 1e6) / 1e6;
};

const isPositive = (value: string) => value.trim() !== '' && Number(value.replace(',', '.')) > 0;
const decimal = (value: string) => value.trim().replace(',', '.');

function ReasonField({ value, onChange, label }: { value: string; onChange: (value: string) => void; label?: string }) {
  const { t } = useTranslation('sales');
  return <TextField label={label ?? t('corrections.reason')} value={value} onChange={onChange} required maxLength={reasonMaxLength} />;
}

/** Almacenes donde puede volver la mercancía: los de la empresa visibles para el usuario, sin los de tránsito. */
function useReturnWarehouses() {
  return useWarehouses().filter((w) => w.isActive && w.type !== 'transit');
}

interface CreditRow {
  quantity: string;
  disposition: Disposition;
  warehouseId: string;
}

/**
 * Nota crédito sobre una factura emitida: cuánto se devuelve de cada línea (sin pasar de lo pendiente) y qué pasa con la
 * mercancía. Se calcula en el servidor con las mismas reglas y descuentos de la factura.
 */
export function CreditNoteForm({ invoice, onDone }: { invoice: SalesDocument; onDone: (created: SalesDocument) => void }) {
  const { t } = useTranslation('sales');
  const format = useFormat();
  const warehouses = useReturnWarehouses();
  const create = useCreateCreditNote();
  const returnable = useQuery({
    queryKey: [...documentsKey('invoices'), 'returnable', invoice.header.id],
    queryFn: ({ signal }) => fetchReturnable(invoice.header.id, signal),
  });
  const [reason, setReason] = useState('');
  const [rows, setRows] = useState<Record<string, CreditRow>>({});
  if (returnable.isPending) return <Spinner label={t('common:table.loading')} />;
  if (returnable.isError) return <ErrorState error={returnable.error} onRetry={() => void returnable.refetch()} />;

  const pendingOf = new Map(returnable.data.map((p) => [p.lineId, p]));
  const lines = invoice.lines.filter((l) => Number(pendingOf.get(l.id)?.pending ?? 0) > 0);
  const isService = (line: SalesLine) => !line.warehouseId;
  const rowOf = (line: SalesLine): CreditRow =>
    rows[line.id] ?? { quantity: '', disposition: isService(line) ? 'none' : 'restock', warehouseId: '' };
  const change = (line: SalesLine, patch: Partial<CreditRow>) => setRows((current) => ({ ...current, [line.id]: { ...rowOf(line), ...patch } }));
  const everything = () =>
    setRows(Object.fromEntries(lines.map((l) => [l.id, { ...rowOf(l), quantity: String(inUnit(l, Number(pendingOf.get(l.id)!.pending))) }])));
  const chosen = lines.filter((l) => isPositive(rowOf(l).quantity));

  if (lines.length === 0) return <p className="text-sm text-muted-foreground">{t('corrections.creditNote.nothing')}</p>;
  return (
    <FormShell
      error={create.error}
      disabled={create.isPending || reason.trim() === '' || chosen.length === 0}
      submitLabel={t('corrections.issue')}
      onSubmit={() =>
        create.mutate(
          {
            invoiceId: invoice.header.id,
            reason: reason.trim(),
            lines: chosen.map((l) => {
              const row = rowOf(l);
              return {
                invoiceLineId: l.id,
                quantity: decimal(row.quantity),
                disposition: row.disposition,
                warehouseId: (row.disposition === 'restock' || row.disposition === 'quarantine') && row.warehouseId ? row.warehouseId : null,
              };
            }),
          },
          { onSuccess: onDone },
        )
      }
    >
      <ReasonField value={reason} onChange={setReason} />
      <div className="flex justify-end">
        <Button type="button" variant="outline" size="sm" onClick={everything}>
          {t('corrections.creditNote.all')}
        </Button>
      </div>
      <div className="overflow-x-auto">
      <table className="w-full min-w-[36rem] text-sm">
        <caption className="sr-only">{t('corrections.creditNote.lines')}</caption>
        <thead className="border-b border-border text-left">
          <tr>
            <th scope="col" className="py-1 pr-2 font-medium">{t('quick.product')}</th>
            <th scope="col" className="py-1 pr-2 text-right font-medium">{t('corrections.returnable')}</th>
            <th scope="col" className="py-1 pr-2 font-medium">{t('corrections.creditNote.quantity')}</th>
            <th scope="col" className="py-1 pr-2 font-medium">{t('corrections.disposition.label')}</th>
            <th scope="col" className="py-1 font-medium">{t('corrections.warehouse')}</th>
          </tr>
        </thead>
        <tbody>
          {lines.map((line) => {
            const row = rowOf(line);
            const pending = inUnit(line, Number(pendingOf.get(line.id)!.pending));
            const needsWarehouse = row.disposition === 'restock' || row.disposition === 'quarantine';
            return (
              <tr key={line.id} className="border-b border-border align-top last:border-0">
                <td className="py-1 pr-2">{line.description}</td>
                <td className="py-1 pr-2 text-right tabular-nums">
                  {format.quantity(pending)} {line.unit}
                </td>
                <td className="py-1 pr-2">
                  <Input
                    className="w-24"
                    inputMode="decimal"
                    aria-label={t('corrections.creditNote.quantityOf', { name: line.description })}
                    aria-invalid={Number(decimal(row.quantity)) > pending ? true : undefined}
                    value={row.quantity}
                    onChange={(e) => change(line, { quantity: e.target.value })}
                  />
                </td>
                <td className="py-1 pr-2">
                  <NativeSelect
                    aria-label={t('corrections.disposition.of', { name: line.description })}
                    value={row.disposition}
                    onChange={(e) => change(line, { disposition: e.target.value as Disposition, warehouseId: '' })}
                  >
                    {(isService(line) ? (['none'] as Disposition[]) : dispositions).map((d) => (
                      <option key={d} value={d}>
                        {t(`corrections.disposition.${d}`)}
                      </option>
                    ))}
                  </NativeSelect>
                </td>
                <td className="py-1">
                  {needsWarehouse ? (
                    <NativeSelect
                      aria-label={t('corrections.warehouseOf', { name: line.description })}
                      value={row.warehouseId}
                      onChange={(e) => change(line, { warehouseId: e.target.value })}
                    >
                      <option value="">
                        {t(row.disposition === 'restock' ? 'corrections.sameWarehouse' : 'corrections.branchQuarantine')}
                      </option>
                      {warehouses.map((w) => (
                        <option key={w.id} value={w.id}>
                          {w.code} · {w.name}
                        </option>
                      ))}
                    </NativeSelect>
                  ) : (
                    <span className="text-muted-foreground">—</span>
                  )}
                </td>
              </tr>
            );
          })}
        </tbody>
      </table>
      </div>
      <p className="text-xs text-muted-foreground">{t('corrections.creditNote.help')}</p>
    </FormShell>
  );
}

interface Adjustment {
  quantity: string;
  unitPrice: string;
}

interface Charge {
  key: number;
  description: string;
  quantity: string;
  unitPrice: string;
  taxCategory: string;
}

/** Cantidad como texto para editarla: sin los ceros de la escala de la Api («2.000000» → «2»). */
const editable = (quantity: number | string) => String(Number(quantity));

/** Nota débito: lo que se cobra de más por unidad en líneas de la factura, y otros cargos (flete, intereses...). */
export function DebitNoteForm({ invoice, onDone }: { invoice: SalesDocument; onDone: (created: SalesDocument) => void }) {
  const { t } = useTranslation('sales');
  const create = useCreateDebitNote();
  const taxCategories = useTaxCategories().data ?? [];
  const [reason, setReason] = useState('');
  const [adjustments, setAdjustments] = useState<Record<string, Adjustment>>({});
  const [charges, setCharges] = useState<Charge[]>([]);
  const adjustmentOf = (line: SalesLine): Adjustment => adjustments[line.id] ?? { quantity: editable(line.quantity), unitPrice: '' };
  const adjusted = invoice.lines.filter((l) => isPositive(adjustmentOf(l).unitPrice) && isPositive(adjustmentOf(l).quantity));
  const filledCharges = charges.filter((c) => c.description.trim() !== '' && isPositive(c.quantity) && isPositive(c.unitPrice));
  const changeCharge = (key: number, patch: Partial<Charge>) => setCharges((current) => current.map((c) => (c.key === key ? { ...c, ...patch } : c)));

  return (
    <FormShell
      error={create.error}
      disabled={create.isPending || reason.trim() === '' || adjusted.length + filledCharges.length === 0}
      submitLabel={t('corrections.issue')}
      onSubmit={() =>
        create.mutate(
          {
            invoiceId: invoice.header.id,
            reason: reason.trim(),
            lines: [
              ...adjusted.map((l) => ({
                invoiceLineId: l.id,
                description: null,
                quantity: decimal(adjustmentOf(l).quantity),
                unitPrice: decimal(adjustmentOf(l).unitPrice),
              })),
              ...filledCharges.map((c) => ({
                invoiceLineId: null,
                description: c.description.trim(),
                quantity: decimal(c.quantity),
                unitPrice: decimal(c.unitPrice),
                taxCategory: c.taxCategory || null,
              })),
            ],
          },
          { onSuccess: onDone },
        )
      }
    >
      <ReasonField value={reason} onChange={setReason} />
      <div className="overflow-x-auto">
      <table className="w-full min-w-[28rem] text-sm">
        <caption className="text-left font-medium">{t('corrections.debitNote.adjustments')}</caption>
        <thead className="border-b border-border text-left">
          <tr>
            <th scope="col" className="py-1 pr-2 font-medium">{t('quick.product')}</th>
            <th scope="col" className="py-1 pr-2 font-medium">{t('quick.quantity')}</th>
            <th scope="col" className="py-1 font-medium">{t('corrections.debitNote.extraPrice')}</th>
          </tr>
        </thead>
        <tbody>
          {invoice.lines.map((line) => (
            <tr key={line.id} className="border-b border-border last:border-0">
              <td className="py-1 pr-2">{line.description}</td>
              <td className="py-1 pr-2">
                <Input
                  className="w-24"
                  inputMode="decimal"
                  aria-label={t('corrections.debitNote.quantityOf', { name: line.description })}
                  value={adjustmentOf(line).quantity}
                  onChange={(e) => setAdjustments((c) => ({ ...c, [line.id]: { ...adjustmentOf(line), quantity: e.target.value } }))}
                />
              </td>
              <td className="py-1">
                <Input
                  className="w-32"
                  inputMode="decimal"
                  aria-label={t('corrections.debitNote.extraPriceOf', { name: line.description })}
                  value={adjustmentOf(line).unitPrice}
                  onChange={(e) => setAdjustments((c) => ({ ...c, [line.id]: { ...adjustmentOf(line), unitPrice: e.target.value } }))}
                />
              </td>
            </tr>
          ))}
        </tbody>
      </table>
      </div>
      <div className="space-y-2">
        <p className="text-sm font-medium">{t('corrections.debitNote.charges')}</p>
        {charges.length > 0 ? (
          <div aria-hidden className="hidden gap-2 text-xs font-medium text-muted-foreground sm:grid sm:grid-cols-[minmax(0,2fr)_6rem_8rem_minmax(0,1fr)_2.5rem]">
            <span>{t('corrections.debitNote.chargeDescriptionLabel')}</span>
            <span>{t('quick.quantity')}</span>
            <span>{t('corrections.debitNote.chargePriceLabel')}</span>
            <span>{t('corrections.debitNote.chargeTaxLabel')}</span>
          </div>
        ) : null}
        {charges.map((charge, index) => (
          <div key={charge.key} className="grid grid-cols-2 items-center gap-2 sm:grid-cols-[minmax(0,2fr)_6rem_8rem_minmax(0,1fr)_2.5rem]">
            <Input
              className="col-span-2 sm:col-span-1"
              aria-label={t('corrections.debitNote.chargeDescription', { number: index + 1 })}
              placeholder={t('corrections.debitNote.chargePlaceholder')}
              maxLength={500}
              value={charge.description}
              onChange={(e) => changeCharge(charge.key, { description: e.target.value })}
            />
            <Input
              inputMode="decimal"
              aria-label={t('corrections.debitNote.chargeQuantity', { number: index + 1 })}
              value={charge.quantity}
              onChange={(e) => changeCharge(charge.key, { quantity: e.target.value })}
            />
            <Input
              inputMode="decimal"
              aria-label={t('corrections.debitNote.chargePrice', { number: index + 1 })}
              value={charge.unitPrice}
              onChange={(e) => changeCharge(charge.key, { unitPrice: e.target.value })}
            />
            <NativeSelect
              aria-label={t('corrections.debitNote.chargeTax', { number: index + 1 })}
              value={charge.taxCategory}
              onChange={(e) => changeCharge(charge.key, { taxCategory: e.target.value })}
            >
              <option value="">{t('corrections.debitNote.noTax')}</option>
              {taxCategories.map((category) => (
                <option key={category.key} value={category.key}>
                  {category.name}
                </option>
              ))}
            </NativeSelect>
            <Button
              type="button"
              variant="ghost"
              size="sm"
              aria-label={t('corrections.debitNote.removeCharge', { number: index + 1 })}
              onClick={() => setCharges((current) => current.filter((c) => c.key !== charge.key))}
            >
              <Trash2 aria-hidden />
            </Button>
          </div>
        ))}
        <Button
          type="button"
          variant="outline"
          size="sm"
          onClick={() => setCharges((current) => [...current, { key: Date.now() + current.length, description: '', quantity: '1', unitPrice: '', taxCategory: '' }])}
        >
          <Plus aria-hidden />
          {t('corrections.debitNote.addCharge')}
        </Button>
      </div>
      <p className="text-xs text-muted-foreground">{t('corrections.debitNote.help')}</p>
    </FormShell>
  );
}

/** Recepción en el almacén de lo devuelto contra una nota crédito: por defecto, todo lo que falta recibir. */
export function ReturnForm({ note, onDone }: { note: SalesDocument; onDone: (created: SalesDocument) => void }) {
  const { t } = useTranslation('sales');
  const format = useFormat();
  const create = useCreateReturn();
  const receivable = useQuery({
    queryKey: [...documentsKey('credit-notes'), 'receivable', note.header.id],
    queryFn: ({ signal }) => fetchReceivable(note.header.id, signal),
  });
  const [quantities, setQuantities] = useState<Record<string, string>>({});
  if (receivable.isPending) return <Spinner label={t('common:table.loading')} />;
  if (receivable.isError) return <ErrorState error={receivable.error} onRetry={() => void receivable.refetch()} />;

  const pendingOf = new Map<string, LinkedLine>(receivable.data.map((p) => [p.lineId, p]));
  const lines = note.lines.filter((l) => Number(pendingOf.get(l.id)?.pending ?? 0) > 0);
  const pending = (line: SalesLine) => inUnit(line, Number(pendingOf.get(line.id)!.pending));
  const quantityOf = (line: SalesLine) => quantities[line.id] ?? String(pending(line));
  const chosen = lines.filter((l) => isPositive(quantityOf(l)));

  if (lines.length === 0) return <p className="text-sm text-muted-foreground">{t('corrections.return.nothing')}</p>;
  return (
    <FormShell
      error={create.error}
      disabled={create.isPending || chosen.length === 0}
      submitLabel={t('corrections.return.submit')}
      onSubmit={() =>
        create.mutate(
          { creditNoteId: note.header.id, lines: chosen.map((l) => ({ creditNoteLineId: l.id, quantity: decimal(quantityOf(l)) })) },
          { onSuccess: onDone },
        )
      }
    >
      <table className="w-full text-sm">
        <caption className="sr-only">{t('corrections.return.lines')}</caption>
        <thead className="border-b border-border text-left">
          <tr>
            <th scope="col" className="py-1 pr-2 font-medium">{t('quick.product')}</th>
            <th scope="col" className="py-1 pr-2 font-medium">{t('corrections.disposition.label')}</th>
            <th scope="col" className="py-1 pr-2 text-right font-medium">{t('corrections.return.pending')}</th>
            <th scope="col" className="py-1 font-medium">{t('corrections.return.quantity')}</th>
          </tr>
        </thead>
        <tbody>
          {lines.map((line) => (
            <tr key={line.id} className="border-b border-border last:border-0">
              <td className="py-1 pr-2">{line.description}</td>
              <td className="py-1 pr-2">{line.disposition ? t(`corrections.disposition.${line.disposition}`) : '—'}</td>
              <td className="py-1 pr-2 text-right tabular-nums">
                {format.quantity(pending(line))} {line.unit}
              </td>
              <td className="py-1">
                <Input
                  className="w-24"
                  inputMode="decimal"
                  aria-label={t('corrections.return.quantityOf', { name: line.description })}
                  value={quantityOf(line)}
                  onChange={(e) => setQuantities((c) => ({ ...c, [line.id]: e.target.value }))}
                />
              </td>
            </tr>
          ))}
        </tbody>
      </table>
      <p className="text-xs text-muted-foreground">{t('corrections.return.help')}</p>
    </FormShell>
  );
}

/** Anulación con motivo. Si el estado fiscal, los pagos o las notas lo impiden, la Api lo dice y aquí se muestra. */
export function VoidForm({
  kind,
  id,
  rowVersion,
  onDone,
}: {
  kind: SalesKind;
  id: string;
  rowVersion: number | string;
  onDone: () => void;
}) {
  const { t } = useTranslation('sales');
  const voiding = useVoidSalesDocument(kind);
  const [reason, setReason] = useState('');
  return (
    <FormShell
      error={voiding.error}
      disabled={voiding.isPending || reason.trim() === ''}
      submitLabel={t('corrections.void.action')}
      onSubmit={() => voiding.mutate({ id, reason: reason.trim(), rowVersion }, { onSuccess: onDone })}
    >
      <ReasonField value={reason} onChange={setReason} label={t('corrections.void.reason')} />
      <p className="text-xs text-muted-foreground">{t(kind === 'invoices' ? 'corrections.void.helpInvoice' : 'corrections.void.help')}</p>
    </FormShell>
  );
}
