import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { saleUnits, usePriceLists, useResolvedPrice, useUnitName, type PriceQuestion, type ProductDetail } from './api';
import { PriceTable } from './PriceTable';
import { SearchSelect, type Choice } from '@/shared/ui/search-select';
import { fetchParties, listKey, permissions as partiesPermissions } from '@/features/parties/api';
import { usePermissions } from '@/shared/auth/me';
import { todayIn } from '@/shared/i18n/today';
import { useFormat } from '@/shared/i18n/useFormat';
import { useDebouncedValue } from '@/shared/ui/data-table/useDebouncedValue';
import type { DataTableQuery } from '@/shared/ui/data-table/types';
import { ErrorState } from '@/shared/ui/ErrorState';
import { Field } from '@/shared/ui/field';
import { TextField } from '@/shared/ui/form-dialog';
import { NativeSelect } from '@/shared/ui/input';
import { Card, Spinner } from '@/shared/ui/misc';

export function ProductPrices({ detail }: { detail: ProductDetail }) {
  const { t } = useTranslation('catalog');
  const lists = usePriceLists();
  const { product } = detail;
  if (lists.isPending) return <Spinner label={t('common:table.loading')} />;
  if (lists.isError) return <ErrorState error={lists.error} onRetry={() => void lists.refetch()} />;
  const { items, currencies } = lists.data;
  if (items.length === 0) return <p className="text-sm text-muted-foreground">{t('lists.empty')}</p>;
  const used = [...new Set([...items.map((l) => l.currency), ...currencies])];
  return (
    <div className="space-y-6">
      <PriceLookup detail={detail} currencies={used} initialCurrency={(items.find((l) => l.isDefault) ?? items[0])?.currency ?? ''} />
      <PriceTable lists={items} product={{ id: product.id, label: `${product.sku} · ${product.name}` }} caption={t('prices.ofProduct', { name: product.name })} />
    </div>
  );
}

async function fetchCustomers(query: DataTableQuery, signal: AbortSignal) {
  const page = await fetchParties({ ...query, filters: { ...query.filters, roles: 'customer', status: 'active' } }, signal);
  return { ...page, items: page.items.map((p) => ({ id: p.id, label: p.displayName })) };
}

/** El precio que se aplicaría a una venta, con la misma resolución que usará el documento. */
function PriceLookup({ detail, currencies, initialCurrency }: { detail: ProductDetail; currencies: string[]; initialCurrency: string }) {
  const { t } = useTranslation('catalog');
  const format = useFormat();
  const unitName = useUnitName();
  const canReadParties = usePermissions()(partiesPermissions.read);
  const units = saleUnits(detail);
  const [customer, setCustomer] = useState<Choice | null>(null);
  const [form, setForm] = useState({
    unit: detail.product.baseUnit,
    quantity: '1',
    currency: initialCurrency,
    date: todayIn(format.timeZone),
  });
  const set = (change: Partial<typeof form>) => setForm({ ...form, ...change });
  const quantity = useDebouncedValue(form.quantity, 300);
  const question: PriceQuestion | null =
    quantity && form.date
      ? { productId: detail.product.id, ...form, quantity, ...(customer ? { partyId: customer.id } : {}) }
      : null;
  const answer = useResolvedPrice(question);
  const price = answer.data;

  return (
    <Card aria-label={t('lookup.title')}>
      <h2 className="font-semibold">{t('lookup.title')}</h2>
      <p className="mb-4 text-sm text-muted-foreground">{t('lookup.description')}</p>
      <div className="space-y-4">
        <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
          <TextField
            label={t('fields.quantity')}
            type="number"
            min={0}
            step="any"
            value={form.quantity}
            onChange={(value) => set({ quantity: value })}
          />
          <Field label={t('units.unit')}>
            {(c) => (
              <NativeSelect {...c} value={form.unit} onChange={(e) => set({ unit: e.target.value })}>
                {units.map((unit) => (
                  <option key={unit} value={unit}>
                    {unitName(unit)}
                  </option>
                ))}
              </NativeSelect>
            )}
          </Field>
          <TextField label={t('lookup.date')} type="date" value={form.date} onChange={(date) => set({ date })} />
          <Field label={t('lists.currency')}>
            {(c) => (
              <NativeSelect {...c} value={form.currency} onChange={(e) => set({ currency: e.target.value })}>
                {currencies.map((code) => (
                  <option key={code} value={code}>
                    {code}
                  </option>
                ))}
              </NativeSelect>
            )}
          </Field>
        </div>
        {canReadParties ? (
          <SearchSelect
            label={t('lookup.customer')}
            searchLabel={t('lookup.searchCustomer')}
            emptyOption={t('lookup.anyCustomer')}
            queryKey={[...listKey, 'customers']}
            fetchPage={fetchCustomers}
            value={customer}
            onChange={setCustomer}
          />
        ) : null}
      </div>
      <div aria-live="polite" className="mt-4">
        {question === null ? null : answer.isError ? (
          <ErrorState error={answer.error} />
        ) : price ? (
          <>
            <p className="text-2xl font-semibold">
              {format.money(price.unitPrice, price.currency, { maximumFractionDigits: 8 })}{' '}
              <span className="text-sm font-normal text-muted-foreground">
                {t('lookup.perUnit', { unit: unitName(form.unit) })} · {t(price.includesTax ? 'prices.withTax' : 'prices.withoutTax')}
              </span>
            </p>
            <p className="text-sm text-muted-foreground">
              {t(Number(price.minQuantity) === 0 ? 'lookup.sourceAny' : 'lookup.source', {
                list: price.priceListName,
                min: format.quantity(price.minQuantity),
                unit: unitName(price.pricedUnit),
              })}{' '}
              {t('lookup.baseQuantity', { quantity: format.quantity(price.baseQuantity), unit: unitName(detail.product.baseUnit) })}
            </p>
          </>
        ) : (
          <Spinner label={t('common:table.loading')} />
        )}
      </div>
    </Card>
  );
}
