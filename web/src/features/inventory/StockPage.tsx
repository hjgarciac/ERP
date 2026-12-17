import { Link } from '@tanstack/react-router';
import { useCallback, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { fetchStock, stockKey, type StockRow } from './api';
import { fetchProducts, productsKey, useUnitName } from '@/features/catalog/api';
import { catalogProductsRead } from '@/shared/auth/access';
import { usePermissions } from '@/shared/auth/me';
import { useFormat } from '@/shared/i18n/useFormat';
import { useOrgContext } from '@/shared/layout/org';
import { cn } from '@/shared/lib/cn';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { DataTable } from '@/shared/ui/data-table/DataTable';
import type { DataTableColumn, DataTableQuery } from '@/shared/ui/data-table/types';
import { Field } from '@/shared/ui/field';
import { NativeSelect } from '@/shared/ui/input';
import { Badge, PageHeader } from '@/shared/ui/misc';
import { SearchSelect, type Choice } from '@/shared/ui/search-select';

async function fetchStockable(query: DataTableQuery, signal: AbortSignal) {
  const page = await fetchProducts({ ...query, filters: { ...query.filters, type: 'stockable' } }, signal);
  return { ...page, items: page.items.map((p) => ({ id: p.id, label: `${p.sku} · ${p.name}` })) };
}

/** Lo que hay en cada almacén, ubicación y lote. Solo se consulta: lo mueven los documentos. */
export function StockPage() {
  const { t } = useTranslation('inventory');
  const format = useFormat();
  const unitName = useUnitName();
  const canReadProducts = usePermissions()(catalogProductsRead);
  const warehouses = useOrgContext().data?.warehouses ?? [];
  const [product, setProduct] = useState<Choice | null>(null);
  const [warehouseId, setWarehouseId] = useState('');
  usePageTitle(t('stock.title'));

  const productId = product?.id;
  const filter = useMemo(
    () => ({ ...(productId ? { productId } : {}), ...(warehouseId ? { warehouseId } : {}) }),
    [productId, warehouseId],
  );
  const serverExport = useMemo(() => ({ list: 'inventory.stock', parameters: () => filter }), [filter]);
  const fetchPage = useCallback((query: DataTableQuery, signal: AbortSignal) => fetchStock(filter, query, signal), [filter]);

  const columns = useMemo<DataTableColumn<StockRow>[]>(() => {
    const quantity = (id: 'onHand' | 'reserved' | 'available' | 'inTransit'): DataTableColumn<StockRow> => ({
      id,
      header: t(`stock.${id}`),
      align: 'end',
      cell: (row) => (
        <span className={cn('whitespace-nowrap', String(row[id]).startsWith('-') && 'font-medium text-destructive', id === 'available' && 'font-semibold')}>
          {format.quantity(row[id])}
        </span>
      ),
      csv: (row) => ({ decimal: String(row[id]) }),
    });
    return [
      { id: 'sku', header: t('stock.sku'), cell: (row) => <span className="font-mono text-xs whitespace-nowrap">{row.sku}</span>, csv: (row) => row.sku },
      {
        id: 'product',
        header: t('stock.product'),
        cell: (row) =>
          canReadProducts ? (
            <Link to="/catalog/products/$productId" params={{ productId: row.productId }} className="font-medium text-primary hover:underline">
              {row.productName}
            </Link>
          ) : (
            row.productName
          ),
        csv: (row) => row.productName,
      },
      {
        id: 'warehouse',
        header: t('stock.warehouse'),
        cell: (row) => `${row.warehouseCode} · ${row.warehouseName}`,
        csv: (row) => `${row.warehouseCode} · ${row.warehouseName}`,
      },
      {
        id: 'location',
        header: t('stock.location'),
        cell: (row) => (row.locationCode ? `${row.locationCode} · ${row.locationName}` : <span className="text-muted-foreground">{t('stock.noLocation')}</span>),
        csv: (row) => (row.locationCode ? `${row.locationCode} · ${row.locationName}` : null),
      },
      {
        id: 'lot',
        header: t('stock.lot'),
        cell: (row) => <span className="whitespace-nowrap">{row.lotNumber ?? '—'}</span>,
        csv: (row) => row.lotNumber,
      },
      {
        id: 'expiresOn',
        header: t('stock.expiresOn'),
        cell: (row) =>
          row.expiresOn ? (
            <span className="whitespace-nowrap">
              {format.date(row.expiresOn)}
              {row.isExpired ? <Badge className="ml-2 border-destructive text-destructive">{t('stock.expired')}</Badge> : null}
            </span>
          ) : (
            '—'
          ),
        csv: (row) => row.expiresOn,
      },
      quantity('onHand'),
      quantity('reserved'),
      quantity('available'),
      quantity('inTransit'),
      { id: 'unit', header: t('stock.unit'), cell: (row) => unitName(row.unit), csv: (row) => unitName(row.unit) },
    ];
  }, [t, format, unitName, canReadProducts]);

  return (
    <>
      <PageHeader title={t('stock.title')} description={t('stock.description')} />
      <div className="mb-4 max-w-3xl space-y-4">
        {canReadProducts ? (
          <SearchSelect
            label={t('stock.product')}
            searchLabel={t('stock.searchProduct')}
            emptyOption={t('stock.allProducts')}
            queryKey={[...productsKey, 'stockable']}
            fetchPage={fetchStockable}
            value={product}
            onChange={setProduct}
          />
        ) : null}
        <div className="grid gap-4 sm:grid-cols-2">
          <Field label={t('stock.warehouse')}>
            {(c) => (
              <NativeSelect {...c} value={warehouseId} onChange={(e) => setWarehouseId(e.target.value)}>
                <option value="">{t('stock.allWarehouses')}</option>
                {warehouses.map((w) => (
                  <option key={w.id} value={w.id}>
                    {`${w.code} · ${w.name}`}
                  </option>
                ))}
              </NativeSelect>
            )}
          </Field>
        </div>
      </div>
      <DataTable
        // Otro filtro empieza por su primera página: el cursor anterior no le sirve.
        key={JSON.stringify(filter)}
        caption={t('stock.title')}
        columns={columns}
        queryKey={[...stockKey, filter]}
        fetchPage={fetchPage}
        getRowId={(row) => row.id}
        searchable={false}
        exportFileName={t('stock.exportFileName')}
        serverExport={serverExport}
      />
    </>
  );
}
