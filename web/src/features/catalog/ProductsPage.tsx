import { Link, useNavigate } from '@tanstack/react-router';
import { Plus, ScanBarcode } from 'lucide-react';
import { useMemo, useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import {
  fetchProducts,
  permissions,
  productsKey,
  productTypes,
  useCategories,
  useFindBarcode,
  useUnitName,
  type ProductListItem,
  productExport,
} from './api';
import { ProductForm } from './ProductForm';
import { translateError } from '@/shared/api/queryClient';
import { usePermissions } from '@/shared/auth/me';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { Button } from '@/shared/ui/button';
import { DataTable } from '@/shared/ui/data-table/DataTable';
import type { DataTableColumn } from '@/shared/ui/data-table/types';
import { Field } from '@/shared/ui/field';
import { FormDialog } from '@/shared/ui/form-dialog';
import { Input } from '@/shared/ui/input';
import { Badge, PageHeader } from '@/shared/ui/misc';
import { toast } from '@/shared/ui/toast-store';

export function ProductsPage() {
  const { t } = useTranslation('catalog');
  const canWrite = usePermissions()(permissions.productsWrite);
  const navigate = useNavigate();
  const categories = useCategories().data;
  const unitName = useUnitName();
  const [creating, setCreating] = useState(false);
  usePageTitle(t('products.title'));

  const columns = useMemo<DataTableColumn<ProductListItem>[]>(() => {
    const categoryOf = (p: ProductListItem) => categories?.find((c) => c.id === p.categoryId)?.name ?? '—';
    const typeOf = (p: ProductListItem) => t(`types.${p.type}`, { defaultValue: p.type });
    const statusOf = (p: ProductListItem) => t(p.isActive ? 'status.active' : 'status.inactive');
    return [
      {
        id: 'sku',
        header: t('fields.sku'),
        cell: (p) => <span className="font-mono text-xs whitespace-nowrap">{p.sku}</span>,
        csv: (p) => p.sku,
      },
      {
        id: 'name',
        header: t('fields.name'),
        cell: (p) => (
          <>
            <Link to="/catalog/products/$productId" params={{ productId: p.id }} className="font-medium text-primary hover:underline">
              {p.name}
            </Link>
            {p.parentId ? <Badge className="ml-2">{t('variants.one')}</Badge> : null}
          </>
        ),
        csv: (p) => p.name,
      },
      {
        id: 'type',
        header: t('fields.type'),
        cell: typeOf,
        csv: typeOf,
        filter: { type: 'select', options: productTypes.map((type) => ({ value: type, label: t(`types.${type}`) })) },
      },
      {
        id: 'category',
        header: t('fields.category'),
        cell: categoryOf,
        csv: categoryOf,
        filter: { type: 'select', options: (categories ?? []).map((c) => ({ value: c.id, label: c.name })) },
      },
      { id: 'baseUnit', header: t('fields.baseUnit'), cell: (p) => unitName(p.baseUnit), csv: (p) => unitName(p.baseUnit) },
      {
        id: 'status',
        header: t('fields.status'),
        cell: (p) => <Badge>{statusOf(p)}</Badge>,
        csv: statusOf,
        filter: {
          type: 'select',
          options: [
            { value: 'active', label: t('status.active') },
            { value: 'inactive', label: t('status.inactive') },
          ],
        },
      },
    ];
  }, [t, categories, unitName]);

  return (
    <>
      <PageHeader
        title={t('products.title')}
        description={t('products.description')}
        actions={
          canWrite ? (
            <Button onClick={() => setCreating(true)}>
              <Plus aria-hidden />
              {t('products.new')}
            </Button>
          ) : null
        }
      />
      <BarcodeSearch />
      <DataTable
        caption={t('products.title')}
        columns={columns}
        queryKey={productsKey}
        fetchPage={fetchProducts}
        getRowId={(p) => p.id}
        exportFileName={t('products.exportFileName')}
        serverExport={productExport}
      />
      <FormDialog open={creating} title={t('products.new')} description={t('products.formDescription')} onClose={() => setCreating(false)}>
        <ProductForm
          existing={null}
          onDone={(product) => void navigate({ to: '/catalog/products/$productId', params: { productId: product.id } })}
        />
      </FormDialog>
    </>
  );
}

/** Un lector escribe el código y pulsa Entrar: abre la ficha sin tocar nada más. */
function BarcodeSearch() {
  const { t } = useTranslation('catalog');
  const navigate = useNavigate();
  const unitName = useUnitName();
  const find = useFindBarcode();
  const [text, setText] = useState('');
  const code = text.trim();
  const submit = (event: FormEvent) => {
    event.preventDefault();
    if (!code || find.isPending) return;
    find.mutate(code, {
      onSuccess: ({ productId, unit }) => {
        toast({ variant: 'success', title: t('barcodes.found', { code, unit: unitName(unit) }) });
        void navigate({ to: '/catalog/products/$productId', params: { productId } });
      },
    });
  };
  return (
    <form onSubmit={submit} className="mb-4 max-w-md">
      <Field label={t('barcodes.search')} help={t('barcodes.searchHelp')} error={find.error ? translateError(find.error) : undefined}>
        {(c) => (
          <div className="flex gap-2">
            <Input
              {...c}
              autoComplete="off"
              maxLength={64}
              value={text}
              // Lo siguiente que se lea sustituye a lo anterior.
              onFocus={(e) => e.target.select()}
              onChange={(e) => {
                setText(e.target.value);
                if (find.error) find.reset();
              }}
            />
            <Button type="submit" variant="outline" disabled={!code || find.isPending}>
              <ScanBarcode aria-hidden />
              {t('barcodes.open')}
            </Button>
          </div>
        )}
      </Field>
    </form>
  );
}
