import { Link } from '@tanstack/react-router';
import { Ban, CalendarClock, Plus } from 'lucide-react';
import { useCallback, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { fetchPrices, permissions, pricesKey, useUnitName, useVoidPrice, type PriceList, type PriceRow } from './api';
import { EndPriceForm, PriceForm } from './PriceForms';
import type { Choice } from '@/shared/ui/search-select';
import { usePermissions } from '@/shared/auth/me';
import { todayIn } from '@/shared/i18n/today';
import { useFormat } from '@/shared/i18n/useFormat';
import { cn } from '@/shared/lib/cn';
import { validityOn } from '@/shared/lib/validity';
import { Button } from '@/shared/ui/button';
import { ConfirmDialog } from '@/shared/ui/confirm-dialog';
import { DataTable } from '@/shared/ui/data-table/DataTable';
import type { DataTableColumn, DataTableQuery } from '@/shared/ui/data-table/types';
import { FormDialog, TextField } from '@/shared/ui/form-dialog';
import { Badge } from '@/shared/ui/misc';
import { toast } from '@/shared/ui/toast-store';

/** Precios de una lista o de un producto: la columna del otro lado solo aparece si hace falta. */
export function PriceTable({
  lists,
  priceList,
  product,
  caption,
}: {
  lists: PriceList[];
  priceList?: PriceList;
  product?: Choice;
  caption: string;
}) {
  const { t } = useTranslation('catalog');
  const format = useFormat();
  const unitName = useUnitName();
  const canWrite = usePermissions()(permissions.pricesWrite);
  const voidPrice = useVoidPrice();
  const [on, setOn] = useState('');
  const [registering, setRegistering] = useState(false);
  const [ending, setEnding] = useState<PriceRow | null>(null);
  const [voiding, setVoiding] = useState<PriceRow | null>(null);
  const today = todayIn(format.timeZone);
  const priceListId = priceList?.id;
  const productId = product?.id;

  const filter = useMemo(
    () => ({ ...(priceListId ? { priceListId } : {}), ...(productId ? { productId } : {}), on }),
    [priceListId, productId, on],
  );
  const fetchPage = useCallback((query: DataTableQuery, signal: AbortSignal) => fetchPrices(filter, query, signal), [filter]);

  const columns = useMemo<DataTableColumn<PriceRow>[]>(() => {
    const listOf = (row: PriceRow) => lists.find((l) => l.id === row.price.priceListId);
    const validity = ({ price }: PriceRow) =>
      price.validTo
        ? t('prices.range', { from: format.date(price.validFrom), to: format.date(price.validTo) })
        : t('prices.openRange', { from: format.date(price.validFrom) });
    const situation = ({ price }: PriceRow) => t(`prices.validity.${validityOn(price, today)}`);
    return [
      ...(priceListId
        ? []
        : [
            {
              id: 'list',
              header: t('prices.list'),
              cell: (row: PriceRow) => listOf(row)?.name ?? '—',
              csv: (row: PriceRow) => listOf(row)?.name ?? null,
            },
          ]),
      { id: 'sku', header: t('fields.sku'), cell: (row) => <span className="font-mono text-xs">{row.sku}</span>, csv: (row) => row.sku },
      ...(productId
        ? []
        : [
            {
              id: 'product',
              header: t('product'),
              cell: (row: PriceRow) => (
                <Link
                  to="/catalog/products/$productId"
                  params={{ productId: row.price.productId }}
                  search={{ tab: 'prices' }}
                  className="font-medium text-primary hover:underline"
                >
                  {row.productName}
                </Link>
              ),
              csv: (row: PriceRow) => row.productName,
            },
          ]),
      { id: 'unit', header: t('units.unit'), cell: (row) => unitName(row.price.unit), csv: (row) => unitName(row.price.unit) },
      {
        id: 'minQuantity',
        header: t('prices.minQuantity'),
        align: 'end',
        cell: (row) => format.quantity(row.price.minQuantity),
        csv: (row) => ({ decimal: String(row.price.minQuantity) }),
      },
      {
        id: 'price',
        header: t('prices.price'),
        align: 'end',
        cell: (row) => {
          const currency = listOf(row)?.currency;
          return (
            <span className={cn('whitespace-nowrap', row.price.isVoided && 'text-muted-foreground line-through')}>
              {currency ? format.money(row.price.price, currency, { maximumFractionDigits: 8 }) : format.quantity(row.price.price, 8)}
            </span>
          );
        },
        csv: (row) => ({ decimal: String(row.price.price) }),
      },
      {
        id: 'validity',
        header: t('prices.validityTitle'),
        cell: (row) => (
          <>
            <Badge className={validityOn(row.price, today) === 'current' ? 'border-primary text-primary' : undefined}>{situation(row)}</Badge>{' '}
            <span className="text-muted-foreground">{validity(row)}</span>
          </>
        ),
        csv: (row) => `${situation(row)}: ${validity(row)}`,
      },
      ...(canWrite
        ? [
            {
              id: 'actions',
              header: t('fields.actions'),
              align: 'end' as const,
              cell: (row: PriceRow) =>
                row.price.isVoided ? null : (
                  <div className="flex justify-end gap-1">
                    <Button
                      variant="ghost"
                      size="icon"
                      aria-label={t('prices.changeEndNamed', { name: row.productName, from: format.date(row.price.validFrom) })}
                      onClick={() => setEnding(row)}
                    >
                      <CalendarClock aria-hidden />
                    </Button>
                    <Button
                      variant="ghost"
                      size="icon"
                      aria-label={t('prices.voidNamed', { name: row.productName, from: format.date(row.price.validFrom) })}
                      onClick={() => setVoiding(row)}
                    >
                      <Ban aria-hidden />
                    </Button>
                  </div>
                ),
            },
          ]
        : []),
    ];
  }, [t, format, unitName, lists, priceListId, productId, today, canWrite]);

  return (
    <section aria-label={caption}>
      <div className="mb-4 flex flex-wrap items-end justify-between gap-4">
        <TextField label={t('prices.on')} help={t('prices.onHelp')} type="date" value={on} onChange={setOn} />
        {canWrite ? (
          <Button disabled={lists.length === 0} onClick={() => setRegistering(true)}>
            <Plus aria-hidden />
            {t('prices.register')}
          </Button>
        ) : null}
      </div>
      <DataTable
        // Otro filtro empieza por su primera página: el cursor anterior no le sirve.
        key={JSON.stringify(filter)}
        caption={caption}
        columns={columns}
        queryKey={[...pricesKey, filter]}
        fetchPage={fetchPage}
        getRowId={(row) => row.price.id}
        searchable={!product}
        exportFileName={t('prices.exportFileName')}
      />
      <FormDialog
        open={registering}
        title={t('prices.register')}
        description={t('prices.registerDescription')}
        onClose={() => setRegistering(false)}
      >
        <PriceForm lists={lists} priceListId={priceListId ?? null} product={product ?? null} onDone={() => setRegistering(false)} />
      </FormDialog>
      <FormDialog
        open={ending !== null}
        title={t('prices.endTitle', { name: ending?.productName })}
        description={t('prices.endDescription')}
        onClose={() => setEnding(null)}
      >
        {ending ? <EndPriceForm price={ending.price} onDone={() => setEnding(null)} /> : null}
      </FormDialog>
      <ConfirmDialog
        open={voiding !== null}
        onOpenChange={() => setVoiding(null)}
        title={t('prices.voidTitle', { name: voiding?.productName })}
        description={t('prices.voidDescription')}
        confirmLabel={t('prices.void')}
        destructive
        onConfirm={() => {
          if (voiding) voidPrice.mutate({ id: voiding.price.id }, { onSuccess: () => toast({ variant: 'success', title: t('prices.voided') }) });
        }}
      />
    </section>
  );
}
