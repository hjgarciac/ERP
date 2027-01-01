import { useQueries, useQuery } from '@tanstack/react-query';
import { useNavigate } from '@tanstack/react-router';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import {
  documentsKey,
  fetchInvoiceable,
  fetchPurchaseDocuments,
  purchasingKey,
  useInvoiceReceipts,
  type InvoiceLineInput,
  type PurchaseDocument,
} from './api';
import { fetchParties } from '@/features/parties/api';
import { useFormat } from '@/shared/i18n/useFormat';
import { useActiveOrg } from '@/shared/layout/org';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { Button } from '@/shared/ui/button';
import type { DataTableQuery } from '@/shared/ui/data-table/types';
import { ErrorState } from '@/shared/ui/ErrorState';
import { Field } from '@/shared/ui/field';
import { Input } from '@/shared/ui/input';
import { Card, PageHeader, Spinner } from '@/shared/ui/misc';
import { SearchSelect, type Choice } from '@/shared/ui/search-select';
import { toast } from '@/shared/ui/toast-store';

/** Lo que se factura de una línea de recepción: cantidad en su unidad y, si no viene, el precio de la orden. */
interface Entry {
  quantity: string;
  unitPrice: string;
}

const fetchSuppliers = async (query: DataTableQuery, signal: AbortSignal) => {
  const found = await fetchParties({ ...query, filters: { ...query.filters, roles: 'supplier' } }, signal);
  return { ...found, items: found.items.map((p): Choice => ({ id: p.id, label: p.idNumber ? `${p.displayName} · ${p.idNumber}` : p.displayName })) };
};

const decimal = (value: string) => value.trim().replace(',', '.');

/**
 * Factura del proveedor contra lo recibido: se eligen sus recepciones y, por línea, cuánto y a qué precio cobra. Al emitir se
 * concilia con la orden y lo recibido (3 vías); fuera de las tolerancias no se emite.
 */
export function InvoiceFromReceiptsPage() {
  const { t } = useTranslation('purchasing');
  usePageTitle(t('fromReceipts.title'));
  const format = useFormat();
  const navigate = useNavigate();
  const org = useActiveOrg();
  const branch = org?.branch ?? null;
  const usesControl = Boolean(org?.company.usesCertificates);
  const [supplier, setSupplier] = useState<Choice | null>(null);
  const [chosen, setChosen] = useState<string[]>([]);
  const [entries, setEntries] = useState<Record<string, Entry>>({});
  const [supplierNumber, setSupplierNumber] = useState('');
  const [supplierDate, setSupplierDate] = useState('');
  const [controlNumber, setControlNumber] = useState('');
  const invoice = useInvoiceReceipts();

  const receipts = useQuery({
    queryKey: [...documentsKey('receipts'), branch?.id ?? null, supplier?.id ?? null, 'issued'],
    queryFn: ({ signal }) =>
      fetchPurchaseDocuments('receipts', branch?.id, { cursor: null, limit: 100, filters: { status: 'issued', supplierId: supplier!.id } }, signal),
    enabled: supplier !== null && branch !== null,
  });
  const invoiceable = useQueries({
    queries: chosen.map((id) => ({
      queryKey: [...purchasingKey, 'invoiceable', id],
      queryFn: ({ signal }: { signal: AbortSignal }) => fetchInvoiceable(id, signal),
    })),
  });

  const lines = chosen.flatMap((receiptId, index) =>
    (invoiceable[index]?.data ?? []).filter((l) => Number(l.pending) > 0).map((l) => ({ receiptId, line: l })),
  );
  const entry = (lineId: string, pending: number | string): Entry => entries[lineId] ?? { quantity: String(Number(pending)), unitPrice: '' };
  const toInvoice: InvoiceLineInput[] = lines.flatMap(({ line }) => {
    const e = entry(line.lineId, line.pending);
    return Number(decimal(e.quantity)) > 0
      ? [{ receiptLineId: line.lineId, quantity: decimal(e.quantity), ...(e.unitPrice.trim() ? { unitPrice: decimal(e.unitPrice) } : {}) }]
      : [];
  });
  const complete = chosen.length > 0 && toInvoice.length > 0 && supplierNumber.trim() !== '';

  const toggle = (id: string, on: boolean) => setChosen((current) => (on ? [...current, id] : current.filter((c) => c !== id)));
  const submit = () => {
    if (!complete || invoice.isPending) return;
    invoice.mutate(
      {
        receiptIds: chosen,
        supplierNumber: supplierNumber.trim(),
        supplierDate: supplierDate || null,
        ...(usesControl && controlNumber.trim() ? { controlNumber: controlNumber.trim() } : {}),
        lines: toInvoice,
      },
      {
        onSuccess: (issued: PurchaseDocument) => {
          toast({
            variant: 'success',
            title: t('fromReceipts.issued', { number: issued.header.number ?? '' }),
            description: format.money(issued.header.total, issued.header.currency),
          });
          void navigate({ to: '/purchasing/invoices' });
        },
      },
    );
  };

  if (!branch) return <p className="text-sm text-muted-foreground">{t('quick.noBranch')}</p>;

  return (
    <>
      <PageHeader title={t('fromReceipts.title')} description={t('fromReceipts.description')} />
      <div className="space-y-4">
        <Card className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
          <div className="sm:col-span-2">
            <SearchSelect
              label={t('entry.supplier')}
              searchLabel={t('entry.supplierSearch')}
              emptyOption={t('entry.noSupplier')}
              queryKey={[...purchasingKey, 'suppliers', 'all']}
              fetchPage={fetchSuppliers}
              value={supplier}
              onChange={(value) => {
                setSupplier(value);
                setChosen([]);
                setEntries({});
              }}
            />
          </div>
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
        </Card>

        {supplier ? (
          <Card className="space-y-2">
            <h2 className="text-sm font-medium">{t('fromReceipts.receipts')}</h2>
            {receipts.isLoading ? <Spinner label={t('common:table.loading')} /> : null}
            {receipts.isError ? <ErrorState error={receipts.error} /> : null}
            {receipts.data && receipts.data.items.length === 0 ? <p className="text-sm text-muted-foreground">{t('fromReceipts.none')}</p> : null}
            {receipts.data?.items.map((r) => (
              <label key={r.id} className="flex items-center gap-2 text-sm">
                <input type="checkbox" checked={chosen.includes(r.id)} onChange={(e) => toggle(r.id, e.target.checked)} />
                {`${r.number ?? '—'} · ${r.documentDate ? format.date(r.documentDate) : ''} · ${format.money(r.total, r.currency)}`}
              </label>
            ))}
          </Card>
        ) : null}

        {lines.length > 0 ? (
          <Card className="overflow-x-auto">
            <table className="w-full text-sm">
              <caption className="sr-only">{t('fromReceipts.lines')}</caption>
              <thead>
                <tr className="text-left text-muted-foreground">
                  <th className="p-2">{t('entry.product')}</th>
                  <th className="p-2 text-right">{t('fromReceipts.pending')}</th>
                  <th className="p-2">{t('fromReceipts.quantity')}</th>
                  <th className="p-2">{t('fromReceipts.unitPrice')}</th>
                </tr>
              </thead>
              <tbody>
                {lines.map(({ line }) => {
                  const e = entry(line.lineId, line.pending);
                  const set = (patch: Partial<Entry>) => setEntries((all) => ({ ...all, [line.lineId]: { ...e, ...patch } }));
                  return (
                    <tr key={line.lineId} className="border-t border-border">
                      <td className="p-2">{line.description}</td>
                      <td className="p-2 text-right tabular-nums">{`${format.quantity(line.pending)} ${line.unit}`}</td>
                      <td className="p-2">
                        <Input aria-label={t('fromReceipts.quantityOf', { product: line.description })} inputMode="decimal" className="w-24"
                          value={e.quantity} onChange={(ev) => set({ quantity: ev.target.value })} />
                      </td>
                      <td className="p-2">
                        <Input aria-label={t('fromReceipts.unitPriceOf', { product: line.description })} inputMode="decimal" className="w-32"
                          placeholder={t('fromReceipts.orderPrice')} value={e.unitPrice} onChange={(ev) => set({ unitPrice: ev.target.value })} />
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </Card>
        ) : null}

        {invoice.error ? <ErrorState error={invoice.error} /> : null}
        <div className="flex justify-end">
          <Button disabled={!complete || invoice.isPending} onClick={submit}>
            {t('fromReceipts.submit')}
          </Button>
        </div>
      </div>
    </>
  );
}
