import { useMemo } from 'react';
import { useTranslation } from 'react-i18next';
import { fetchDemoProducts, type Product } from './demoProducts';
import { useFormat } from '@/shared/i18n/useFormat';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { DataTable } from '@/shared/ui/data-table/DataTable';
import type { DataTableColumn } from '@/shared/ui/data-table/types';
import { Badge, PageHeader } from '@/shared/ui/misc';

const categories = ['hardware', 'electrical', 'plumbing', 'paint'] as const;

export function ProductsPage() {
  const { t } = useTranslation('catalog');
  const format = useFormat();
  usePageTitle(t('products.title'));

  const columns = useMemo<DataTableColumn<Product>[]>(
    () => [
      { id: 'sku', header: t('products.columns.sku'), cell: (p) => <span className="font-mono text-xs whitespace-nowrap">{p.sku}</span>, sortable: true, csv: (p) => p.sku },
      { id: 'name', header: t('products.columns.name'), cell: (p) => p.name, sortable: true, csv: (p) => p.name },
      {
        id: 'category',
        header: t('products.columns.category'),
        cell: (p) => t(`products.categories.${p.category}`),
        filter: { type: 'select', options: categories.map((c) => ({ value: c, label: t(`products.categories.${c}`) })) },
        csv: (p) => t(`products.categories.${p.category}`),
      },
      {
        id: 'status',
        header: t('products.columns.status'),
        cell: (p) => (
          <Badge className={p.status === 'active' ? 'border-success/50 text-success' : 'text-muted-foreground'}>
            {t(`products.status.${p.status}`)}
          </Badge>
        ),
        filter: {
          type: 'select',
          options: (['active', 'inactive'] as const).map((s) => ({ value: s, label: t(`products.status.${s}`) })),
        },
        csv: (p) => t(`products.status.${p.status}`),
      },
      {
        id: 'unitPrice',
        header: t('products.columns.unitPrice'),
        cell: (p) => format.money(p.unitPrice, p.currency),
        sortable: true,
        align: 'end',
        csv: (p) => ({ decimal: p.unitPrice }),
      },
      { id: 'currency', header: t('products.columns.currency'), cell: (p) => p.currency, csv: (p) => p.currency },
      {
        id: 'updatedAt',
        header: t('products.columns.updatedAt'),
        cell: (p) => format.dateTime(p.updatedAt),
        sortable: true,
        csv: (p) => p.updatedAt,
      },
    ],
    [t, format],
  );

  return (
    <>
      <PageHeader title={t('products.title')} description={t('products.description')} />
      <p className="mb-4 rounded-md border border-warning-foreground/30 bg-warning px-3 py-2 text-sm text-warning-foreground">
        {t('products.demoNotice')}
      </p>
      <DataTable
        caption={t('products.title')}
        columns={columns}
        queryKey={['catalog', 'products', 'demo']}
        fetchPage={fetchDemoProducts}
        getRowId={(p) => p.id}
        exportFileName="productos"
        initialSort={{ columnId: 'sku', direction: 'asc' }}
      />
    </>
  );
}
