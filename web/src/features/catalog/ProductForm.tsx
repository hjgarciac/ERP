import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import {
  productTypes,
  useCategories,
  useCreateProduct,
  useTaxCategories,
  useUnits,
  useUpdateProduct,
  type Category,
  type Product,
  type Unit,
} from './api';
import { ErrorState } from '@/shared/ui/ErrorState';
import { CheckboxField, Field } from '@/shared/ui/field';
import { FormShell, TextField } from '@/shared/ui/form-dialog';
import { NativeSelect } from '@/shared/ui/input';
import { Spinner } from '@/shared/ui/misc';
import { toast } from '@/shared/ui/toast-store';

interface Props {
  existing: Product | null;
  onDone: (product: Product) => void;
}

export function ProductForm(props: Props) {
  const { t } = useTranslation('catalog');
  const units = useUnits();
  const categories = useCategories();
  const taxCategories = useTaxCategories();
  const failed = [units, categories, taxCategories].find((q) => q.isError);
  if (failed) return <ErrorState error={failed.error} onRetry={() => void failed.refetch()} />;
  if (!units.data || !categories.data || !taxCategories.data) return <Spinner label={t('common:table.loading')} />;
  return <Fields {...props} units={units.data.items} categories={categories.data} taxCategories={taxCategories.data} />;
}

function Fields({
  existing,
  onDone,
  units,
  categories,
  taxCategories,
}: Props & { units: Unit[]; categories: Category[]; taxCategories: { key: string; name: string }[] }) {
  const { t } = useTranslation('catalog');
  const create = useCreateProduct();
  const update = useUpdateProduct();
  const [form, setForm] = useState({
    type: existing?.type ?? productTypes[0],
    baseUnit: existing?.baseUnit ?? 'unit',
    sku: existing?.sku ?? '',
    name: existing?.name ?? '',
    categoryId: existing?.categoryId ?? '',
    taxCategory: existing?.taxCategory ?? '',
    costingMethod: existing?.costingMethod ?? 'average',
    tracksLots: existing?.tracksLots ?? false,
    tracksSerials: existing?.tracksSerials ?? false,
    tracksExpiry: existing?.tracksExpiry ?? false,
    isWeighable: existing?.isWeighable ?? false,
    isActive: existing?.isActive ?? true,
  });
  const set = (change: Partial<typeof form>) => setForm({ ...form, ...change });

  const unit = units.find((u) => u.code === form.baseUnit);
  const isStockable = form.type === 'stockable';
  const isWhole = unit?.decimals === 0;
  const isWeight = unit?.category === 'weight';
  // La asignada se sigue viendo aunque su paquete ya no esté instalado.
  const taxOptions = [...taxCategories];
  if (existing?.taxCategory && taxOptions.every((c) => c.key !== existing.taxCategory)) {
    taxOptions.push({ key: existing.taxCategory, name: existing.taxCategory });
  }

  const submit = () => {
    const tracksLots = isStockable && form.tracksLots;
    const data = {
      sku: form.sku,
      name: form.name,
      categoryId: form.categoryId || null,
      taxCategory: form.taxCategory || null,
      costingMethod: form.costingMethod,
      tracksLots,
      tracksSerials: isStockable && isWhole && form.tracksSerials,
      tracksExpiry: tracksLots && form.tracksExpiry,
      isWeighable: isStockable && isWeight && form.isWeighable,
    };
    const onSuccess = (product: Product) => {
      toast({ variant: 'success', title: t('saved', { name: product.name }) });
      onDone(product);
    };
    if (existing) update.mutate({ id: existing.id, ...data, isActive: form.isActive, rowVersion: existing.rowVersion }, { onSuccess });
    else create.mutate({ type: form.type, baseUnit: form.baseUnit, ...data }, { onSuccess });
  };

  return (
    <FormShell
      error={create.error ?? update.error}
      disabled={create.isPending || update.isPending || !form.sku.trim() || !form.name.trim()}
      onSubmit={submit}
    >
      <div className="grid gap-4 sm:grid-cols-[1fr_2fr]">
        <TextField label={t('fields.sku')} required maxLength={64} value={form.sku} onChange={(sku) => set({ sku })} />
        <TextField label={t('fields.name')} required maxLength={200} value={form.name} onChange={(name) => set({ name })} />
      </div>
      {existing === null ? (
        <div className="grid gap-4 sm:grid-cols-2">
          <Field label={t('fields.type')} help={t('products.typeHelp')}>
            {(c) => (
              <NativeSelect {...c} value={form.type} onChange={(e) => set({ type: e.target.value })}>
                {productTypes.map((type) => (
                  <option key={type} value={type}>
                    {t(`types.${type}`)}
                  </option>
                ))}
              </NativeSelect>
            )}
          </Field>
          <Field label={t('fields.baseUnit')} help={t('products.baseUnitHelp')}>
            {(c) => (
              <NativeSelect {...c} value={form.baseUnit} onChange={(e) => set({ baseUnit: e.target.value })}>
                {units
                  .filter((u) => u.isActive)
                  .map((u) => (
                    <option key={u.code} value={u.code}>
                      {u.name}
                    </option>
                  ))}
              </NativeSelect>
            )}
          </Field>
        </div>
      ) : null}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label={t('fields.category')}>
          {(c) => (
            <NativeSelect {...c} value={form.categoryId} onChange={(e) => set({ categoryId: e.target.value })}>
              <option value="">{t('products.noCategory')}</option>
              {categories
                .filter((category) => category.isActive || category.id === existing?.categoryId)
                .map((category) => (
                  <option key={category.id} value={category.id}>
                    {category.name}
                  </option>
                ))}
            </NativeSelect>
          )}
        </Field>
        <Field label={t('fields.taxCategory')} help={t(taxOptions.length > 0 ? 'products.taxCategoryHelp' : 'products.noTaxCategories')}>
          {(c) => (
            <NativeSelect
              {...c}
              disabled={taxOptions.length === 0}
              value={form.taxCategory}
              onChange={(e) => set({ taxCategory: e.target.value })}
            >
              <option value="">{t('products.noTaxCategory')}</option>
              {taxOptions.map((category) => (
                <option key={category.key} value={category.key}>
                  {category.name}
                </option>
              ))}
            </NativeSelect>
          )}
        </Field>
      </div>
      {isStockable ? (
        <>
          <Field label={t('fields.costingMethod')} help={t('products.costingHelp')}>
            {(c) => (
              <NativeSelect {...c} value={form.costingMethod} onChange={(e) => set({ costingMethod: e.target.value })}>
                <option value="average">{t('costing.average')}</option>
                <option value="fifo" disabled>
                  {t('costing.fifo')}
                </option>
              </NativeSelect>
            )}
          </Field>
          <fieldset className="space-y-3">
            <legend className="mb-2 text-sm font-medium">{t('products.tracking')}</legend>
            <CheckboxField
              label={t('fields.tracksLots')}
              help={t('products.lotsHelp')}
              checked={form.tracksLots}
              onChange={(tracksLots) => set({ tracksLots, tracksExpiry: tracksLots && form.tracksExpiry })}
            />
            <CheckboxField
              label={t('fields.tracksExpiry')}
              help={t('products.expiryHelp')}
              checked={form.tracksExpiry}
              onChange={(tracksExpiry) => set({ tracksExpiry, tracksLots: tracksExpiry || form.tracksLots })}
            />
            <CheckboxField
              label={t('fields.tracksSerials')}
              help={t(isWhole ? 'products.serialsHelp' : 'products.serialsDenied')}
              disabled={!isWhole}
              checked={isWhole && form.tracksSerials}
              onChange={(tracksSerials) => set({ tracksSerials })}
            />
            <CheckboxField
              label={t('fields.isWeighable')}
              help={t(isWeight ? 'products.weighableHelp' : 'products.weighableDenied')}
              disabled={!isWeight}
              checked={isWeight && form.isWeighable}
              onChange={(isWeighable) => set({ isWeighable })}
            />
          </fieldset>
        </>
      ) : null}
      {existing ? (
        <CheckboxField label={t('status.active')} help={t('products.activeHelp')} checked={form.isActive} onChange={(isActive) => set({ isActive })} />
      ) : null}
    </FormShell>
  );
}
