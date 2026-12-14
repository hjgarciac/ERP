import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import {
  fetchProducts,
  productsKey,
  saleUnits,
  useCreatePriceList,
  useEndPrice,
  useProduct,
  useRegisterPrice,
  useUnitName,
  useUpdatePriceList,
  type PriceList,
  type PriceRow,
} from './api';
import { SearchSelect, type Choice } from '@/shared/ui/search-select';
import { todayIn } from '@/shared/i18n/today';
import { useFormat } from '@/shared/i18n/useFormat';
import { orNull } from '@/shared/lib/text';
import type { DataTableQuery } from '@/shared/ui/data-table/types';
import { CheckboxField, Field } from '@/shared/ui/field';
import { FormShell, TextField } from '@/shared/ui/form-dialog';
import { NativeSelect } from '@/shared/ui/input';
import { toast } from '@/shared/ui/toast-store';

async function fetchActiveProducts(query: DataTableQuery, signal: AbortSignal) {
  const page = await fetchProducts({ ...query, filters: { ...query.filters, status: 'active' } }, signal);
  return { ...page, items: page.items.map((p) => ({ id: p.id, label: `${p.sku} · ${p.name}` })) };
}

/** @param priceListId Lista fija; `null` para elegirla. @param product Producto fijo; `null` para elegirlo. */
export function PriceForm({
  lists,
  priceListId,
  product: fixedProduct,
  onDone,
}: {
  lists: PriceList[];
  priceListId: string | null;
  product: Choice | null;
  onDone: () => void;
}) {
  const { t } = useTranslation('catalog');
  const { timeZone } = useFormat();
  const unitName = useUnitName();
  const register = useRegisterPrice();
  const active = lists.filter((l) => l.isActive);
  const [product, setProduct] = useState(fixedProduct);
  const [form, setForm] = useState({
    listId: priceListId ?? (active.find((l) => l.isDefault) ?? active[0])?.id ?? '',
    unit: '',
    price: '',
    minQuantity: '',
    validFrom: todayIn(timeZone),
    validTo: '',
  });
  const set = (change: Partial<typeof form>) => setForm({ ...form, ...change });
  const units = saleUnits(useProduct(product?.id ?? null).data);
  const unit = units.includes(form.unit) ? form.unit : (units[0] ?? '');
  const list = lists.find((l) => l.id === form.listId);

  return (
    <FormShell
      error={register.error}
      disabled={register.isPending || !product || !unit || !list || !form.price || !form.validFrom}
      onSubmit={() =>
        register.mutate(
          {
            priceListId: form.listId,
            productId: product?.id ?? null,
            unit,
            price: form.price,
            minQuantity: orNull(form.minQuantity),
            validFrom: form.validFrom,
            validTo: orNull(form.validTo),
          },
          {
            onSuccess: () => {
              toast({ variant: 'success', title: t('prices.registered') });
              onDone();
            },
          },
        )
      }
    >
      {priceListId ? null : (
        <Field label={t('prices.list')}>
          {(c) => (
            <NativeSelect {...c} value={form.listId} onChange={(e) => set({ listId: e.target.value })}>
              {active.map((l) => (
                <option key={l.id} value={l.id}>
                  {`${l.name} (${l.currency})`}
                </option>
              ))}
            </NativeSelect>
          )}
        </Field>
      )}
      {fixedProduct ? null : (
        <SearchSelect
          label={t('product')}
          searchLabel={t('searchProduct')}
          emptyOption={t('choose')}
          queryKey={[...productsKey, 'active']}
          fetchPage={fetchActiveProducts}
          value={product}
          onChange={setProduct}
        />
      )}
      <div className="grid gap-4 sm:grid-cols-2">
        <TextField
          label={list ? t('prices.priceIn', { currency: list.currency }) : t('prices.price')}
          help={list ? t(list.pricesIncludeTax ? 'prices.withTax' : 'prices.withoutTax') : ''}
          type="number"
          min={0}
          step="any"
          required
          value={form.price}
          onChange={(price) => set({ price })}
        />
        <Field label={t('prices.perUnit')}>
          {(c) => (
            <NativeSelect {...c} disabled={units.length === 0} value={unit} onChange={(e) => set({ unit: e.target.value })}>
              {units.map((value) => (
                <option key={value} value={value}>
                  {unitName(value)}
                </option>
              ))}
            </NativeSelect>
          )}
        </Field>
      </div>
      <TextField
        label={t('prices.minQuantity')}
        help={t('prices.minQuantityHelp')}
        type="number"
        min={0}
        step="any"
        value={form.minQuantity}
        onChange={(minQuantity) => set({ minQuantity })}
      />
      <div className="grid gap-4 sm:grid-cols-2">
        <TextField label={t('validFrom')} type="date" required value={form.validFrom} onChange={(validFrom) => set({ validFrom })} />
        <TextField label={t('validTo')} help={t('validToHelp')} type="date" value={form.validTo} onChange={(validTo) => set({ validTo })} />
      </div>
    </FormShell>
  );
}

export function EndPriceForm({ price, onDone }: { price: PriceRow['price']; onDone: () => void }) {
  const { t } = useTranslation('catalog');
  const end = useEndPrice();
  const [validTo, setValidTo] = useState(price.validTo ?? '');
  return (
    <FormShell
      error={end.error}
      disabled={end.isPending}
      onSubmit={() =>
        end.mutate(
          { id: price.id, validTo: orNull(validTo), rowVersion: price.rowVersion },
          {
            onSuccess: () => {
              toast({ variant: 'success', title: t('prices.ended') });
              onDone();
            },
          },
        )
      }
    >
      <TextField label={t('validTo')} help={t('validToHelp')} type="date" value={validTo} onChange={setValidTo} />
    </FormShell>
  );
}

export function PriceListForm({
  existing,
  currencies,
  isFirst,
  onDone,
}: {
  existing: PriceList | null;
  currencies: string[];
  isFirst: boolean;
  onDone: (list: PriceList) => void;
}) {
  const { t } = useTranslation('catalog');
  const create = useCreatePriceList();
  const update = useUpdatePriceList();
  const [form, setForm] = useState({
    name: existing?.name ?? '',
    currency: existing?.currency ?? currencies[0] ?? '',
    pricesIncludeTax: existing?.pricesIncludeTax ?? false,
    isDefault: existing?.isDefault ?? isFirst,
    validFrom: existing?.validFrom ?? '',
    validTo: existing?.validTo ?? '',
    isActive: existing?.isActive ?? true,
  });
  const set = (change: Partial<typeof form>) => setForm({ ...form, ...change });
  const submit = () => {
    const { currency, isActive, ...rest } = form;
    const data = { ...rest, validFrom: orNull(form.validFrom), validTo: orNull(form.validTo) };
    const onSuccess = (list: PriceList) => {
      toast({ variant: 'success', title: t('saved', { name: list.name }) });
      onDone(list);
    };
    if (existing) update.mutate({ id: existing.id, ...data, isActive, rowVersion: existing.rowVersion }, { onSuccess });
    else create.mutate({ ...data, currency }, { onSuccess });
  };
  return (
    <FormShell
      error={create.error ?? update.error}
      disabled={create.isPending || update.isPending || !form.name.trim() || !form.currency}
      onSubmit={submit}
    >
      <TextField label={t('fields.name')} required maxLength={100} value={form.name} onChange={(name) => set({ name })} />
      {existing ? null : (
        <Field label={t('lists.currency')} help={t(currencies.length > 0 ? 'lists.currencyHelp' : 'lists.noCurrencies')}>
          {(c) => (
            <NativeSelect {...c} disabled={currencies.length === 0} value={form.currency} onChange={(e) => set({ currency: e.target.value })}>
              {currencies.map((code) => (
                <option key={code} value={code}>
                  {code}
                </option>
              ))}
            </NativeSelect>
          )}
        </Field>
      )}
      <div className="grid gap-4 sm:grid-cols-2">
        <TextField label={t('validFrom')} help={t('lists.validFromHelp')} type="date" value={form.validFrom} onChange={(validFrom) => set({ validFrom })} />
        <TextField label={t('validTo')} help={t('validToHelp')} type="date" value={form.validTo} onChange={(validTo) => set({ validTo })} />
      </div>
      <CheckboxField
        label={t('lists.includesTax')}
        help={t('lists.includesTaxHelp')}
        checked={form.pricesIncludeTax}
        onChange={(pricesIncludeTax) => set({ pricesIncludeTax })}
      />
      <CheckboxField
        label={t('lists.default')}
        help={t('lists.defaultHelp')}
        checked={form.isDefault}
        onChange={(isDefault) => set({ isDefault })}
      />
      {existing ? (
        <CheckboxField label={t('lists.active')} help={t('lists.activeHelp')} checked={form.isActive} onChange={(isActive) => set({ isActive })} />
      ) : null}
    </FormShell>
  );
}
