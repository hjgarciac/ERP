import { Pencil, Plus, Trash2 } from 'lucide-react';
import { useCallback, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import {
  fetchStockable,
  fetchStockLevels,
  permissions,
  stockLevelsKey,
  useDeleteStockLevel,
  useSaveStockLevel,
  useWarehouses,
  type StockLevel,
} from './api';
import { productsKey, useUnitName } from '@/features/catalog/api';
import { catalogProductsRead } from '@/shared/auth/access';
import { usePermissions } from '@/shared/auth/me';
import { useFormat } from '@/shared/i18n/useFormat';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { Button } from '@/shared/ui/button';
import { ConfirmDialog } from '@/shared/ui/confirm-dialog';
import { DataTable } from '@/shared/ui/data-table/DataTable';
import type { DataTableColumn, DataTableQuery } from '@/shared/ui/data-table/types';
import { Field } from '@/shared/ui/field';
import { FormDialog, FormShell, TextField } from '@/shared/ui/form-dialog';
import { NativeSelect } from '@/shared/ui/input';
import { PageHeader } from '@/shared/ui/misc';
import { SearchSelect, type Choice } from '@/shared/ui/search-select';
import { toast } from '@/shared/ui/toast-store';

/** Cuánto debe haber de cada producto en cada almacén: con esto el reporte de reposición sabe qué pedir. */
export function StockLevelsPage() {
  const { t } = useTranslation('inventory');
  usePageTitle(t('levels.title'));
  const format = useFormat();
  const unitName = useUnitName();
  const can = usePermissions();
  const canManage = can(permissions.stockLevelManage);
  const canChooseProduct = can(catalogProductsRead);
  const warehouses = useWarehouses();
  const [warehouseId, setWarehouseId] = useState('');
  const [editing, setEditing] = useState<StockLevel | 'new' | null>(null);
  const [deleting, setDeleting] = useState<StockLevel | null>(null);
  const remove = useDeleteStockLevel();
  const fetchPage = useCallback((query: DataTableQuery, signal: AbortSignal) => fetchStockLevels(warehouseId, query, signal), [warehouseId]);

  const columns = useMemo<DataTableColumn<StockLevel>[]>(() => {
    const quantity = (id: 'minQuantity' | 'maxQuantity'): DataTableColumn<StockLevel> => ({
      id,
      header: t(`levels.${id}`),
      align: 'end',
      cell: (l) => (l[id] === null ? '—' : format.quantity(l[id])),
      csv: (l) => (l[id] === null ? null : { decimal: String(l[id]) }),
    });
    return [
      { id: 'sku', header: t('stock.sku'), cell: (l) => <span className="font-mono text-xs whitespace-nowrap">{l.sku}</span>, csv: (l) => l.sku },
      { id: 'product', header: t('stock.product'), cell: (l) => l.productName, csv: (l) => l.productName },
      { id: 'warehouse', header: t('stock.warehouse'), cell: (l) => `${l.warehouseCode} · ${l.warehouseName}`, csv: (l) => `${l.warehouseCode} · ${l.warehouseName}` },
      quantity('minQuantity'),
      quantity('maxQuantity'),
      { id: 'unit', header: t('stock.unit'), cell: (l) => unitName(l.unit), csv: (l) => unitName(l.unit) },
      ...(canManage
        ? [
            {
              id: 'actions',
              header: t('levels.actions'),
              cell: (l: StockLevel) => (
                <span className="flex gap-1">
                  <Button variant="ghost" size="sm" aria-label={t('levels.editOf', { product: l.productName, warehouse: l.warehouseName })} onClick={() => setEditing(l)}>
                    <Pencil aria-hidden />
                  </Button>
                  <Button variant="ghost" size="sm" aria-label={t('levels.deleteOf', { product: l.productName, warehouse: l.warehouseName })} onClick={() => setDeleting(l)}>
                    <Trash2 aria-hidden />
                  </Button>
                </span>
              ),
            },
          ]
        : []),
    ];
  }, [t, format, unitName, canManage]);

  return (
    <>
      <PageHeader
        title={t('levels.title')}
        description={t('levels.description')}
        actions={
          canManage && canChooseProduct ? (
            <Button onClick={() => setEditing('new')}>
              <Plus aria-hidden />
              {t('levels.new')}
            </Button>
          ) : null
        }
      />
      <div className="mb-4 max-w-sm">
        <Field label={t('stock.warehouse')}>
          {(c) => (
            <NativeSelect {...c} value={warehouseId} onChange={(e) => setWarehouseId(e.target.value)}>
              <option value="">{t('stock.allWarehouses')}</option>
              {warehouses.map((w) => (
                <option key={w.id} value={w.id}>{`${w.code} · ${w.name}`}</option>
              ))}
            </NativeSelect>
          )}
        </Field>
      </div>
      <DataTable
        key={warehouseId}
        caption={t('levels.title')}
        columns={columns}
        queryKey={[...stockLevelsKey, warehouseId]}
        fetchPage={fetchPage}
        getRowId={(l) => l.id}
        searchable={false}
        exportFileName={t('levels.exportFileName')}
      />
      <FormDialog
        open={editing !== null}
        title={t(editing === 'new' ? 'levels.new' : 'levels.edit')}
        description={t('levels.formDescription')}
        onClose={() => setEditing(null)}
      >
        {editing ? <StockLevelForm existing={editing === 'new' ? null : editing} onDone={() => setEditing(null)} /> : null}
      </FormDialog>
      <ConfirmDialog
        open={deleting !== null}
        onOpenChange={(open) => (open ? undefined : setDeleting(null))}
        title={t('levels.deleteTitle')}
        description={deleting ? t('levels.deleteDescription', { product: deleting.productName, warehouse: deleting.warehouseName }) : ''}
        confirmLabel={t('levels.delete')}
        destructive
        onConfirm={() => {
          if (deleting) remove.mutate({ id: deleting.id }, { onSuccess: () => toast({ variant: 'success', title: t('levels.deleted') }) });
        }}
      />
    </>
  );
}

function StockLevelForm({ existing, onDone }: { existing: StockLevel | null; onDone: () => void }) {
  const { t } = useTranslation('inventory');
  const warehouses = useWarehouses().filter((w) => w.isActive);
  const save = useSaveStockLevel();
  const [product, setProduct] = useState<Choice | null>(null);
  const [warehouseId, setWarehouseId] = useState('');
  const [min, setMin] = useState(String(existing?.minQuantity ?? ''));
  const [max, setMax] = useState(String(existing?.maxQuantity ?? ''));
  const target = existing ? { productId: existing.productId, warehouseId: existing.warehouseId } : product && warehouseId ? { productId: product.id, warehouseId } : null;
  return (
    <FormShell
      error={save.error}
      disabled={!target || min.trim() === '' || save.isPending}
      onSubmit={() =>
        target &&
        save.mutate(
          { ...target, minQuantity: min, maxQuantity: max.trim() ? max : null, rowVersion: existing?.rowVersion ?? null },
          {
            onSuccess: () => {
              toast({ variant: 'success', title: t('levels.saved') });
              onDone();
            },
          },
        )
      }
    >
      {existing ? (
        <p className="text-sm font-medium">{`${existing.sku} · ${existing.productName} — ${existing.warehouseCode} · ${existing.warehouseName}`}</p>
      ) : (
        <>
          <SearchSelect
            label={t('stock.product')}
            searchLabel={t('stock.searchProduct')}
            emptyOption={t('kardex.chooseProduct')}
            queryKey={[...productsKey, 'stockable']}
            fetchPage={fetchStockable}
            value={product}
            onChange={setProduct}
          />
          <Field label={t('stock.warehouse')}>
            {(c) => (
              <NativeSelect {...c} value={warehouseId} onChange={(e) => setWarehouseId(e.target.value)}>
                <option value="">{t('kardex.chooseWarehouse')}</option>
                {warehouses.map((w) => (
                  <option key={w.id} value={w.id}>{`${w.code} · ${w.name}`}</option>
                ))}
              </NativeSelect>
            )}
          </Field>
        </>
      )}
      <div className="grid gap-4 sm:grid-cols-2">
        <TextField label={t('levels.minQuantity')} help={t('levels.minHelp')} type="number" step="any" min={0} required value={min} onChange={setMin} />
        <TextField label={t('levels.maxQuantity')} help={t('levels.maxHelp')} type="number" step="any" min={0} value={max} onChange={setMax} />
      </div>
    </FormShell>
  );
}
