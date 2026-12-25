import { MapPin, Pencil, Plus } from 'lucide-react';
import { useCallback, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { fetchWarehouses, keys, permissions, type Warehouse } from './api';
import { FormDialog } from '@/shared/ui/form-dialog';
import { Locations } from './Locations';
import { BranchSelect, WarehouseForm } from './StructureForms';
import { usePermissions } from '@/shared/auth/me';
import { useActiveOrg, useOrgContext, useOrgReady } from '@/shared/layout/org';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { Button } from '@/shared/ui/button';
import { DataTable } from '@/shared/ui/data-table/DataTable';
import type { DataTableColumn, DataTableQuery } from '@/shared/ui/data-table/types';
import { Field } from '@/shared/ui/field';
import { Badge, PageHeader } from '@/shared/ui/misc';

export function WarehousesPage() {
  const { t } = useTranslation('organization');
  const canManage = usePermissions()(permissions.warehousesManage);
  const context = useOrgContext().data;
  const active = useActiveOrg();
  const [chosen, setChosen] = useState<string | null>(null);
  // Mientras no se elija otra, la sucursal de la cabecera.
  const branchId = chosen ?? active?.branch?.id ?? '';
  const orgReady = useOrgReady();
  const [editing, setEditing] = useState<Warehouse | 'new' | null>(null);
  const [open, setOpen] = useState<Warehouse | null>(null);
  const fetchPage = useCallback((query: DataTableQuery, signal: AbortSignal) => fetchWarehouses(branchId, query, signal), [branchId]);
  usePageTitle(t('warehouses.title'));

  const columns = useMemo<DataTableColumn<Warehouse>[]>(() => {
    const branchOf = (w: Warehouse) => context?.branches.find((b) => b.id === w.branchId)?.name ?? '—';
    return [
      { id: 'code', header: t('code'), cell: (w) => w.code, csv: (w) => w.code },
      { id: 'name', header: t('name'), cell: (w) => w.name, csv: (w) => w.name },
      { id: 'branch', header: t('warehouses.branch'), cell: branchOf, csv: branchOf },
      { id: 'type', header: t('warehouses.type'), cell: (w) => t(`warehouses.types.${w.type}`), csv: (w) => w.type },
      { id: 'negative', header: t('warehouses.negative'), cell: (w) => t(w.allowsNegativeStock ? 'yes' : 'no') },
      { id: 'status', header: t('status'), cell: (w) => <Badge>{t(w.isActive ? 'isActive' : 'isInactive')}</Badge> },
      {
        id: 'actions',
        header: t('actions'),
        align: 'end',
        cell: (w) => (
          <div className="flex justify-end gap-1">
            <Button variant="ghost" size="icon" aria-label={t('locations.open', { name: w.name })} onClick={() => setOpen(w)}>
              <MapPin aria-hidden />
            </Button>
            {canManage ? (
              <Button variant="ghost" size="icon" aria-label={t('edit', { name: w.name })} onClick={() => setEditing(w)}>
                <Pencil aria-hidden />
              </Button>
            ) : null}
          </div>
        ),
      },
    ];
  }, [t, canManage, context]);

  return (
    <>
      <PageHeader
        title={t('warehouses.title')}
        description={t('warehouses.description')}
        actions={
          canManage ? (
            <Button onClick={() => setEditing('new')}>
              <Plus aria-hidden />
              {t('warehouses.new')}
            </Button>
          ) : null
        }
      />
      <div className="mb-4 max-w-sm">
        <Field label={t('warehouses.branch')}>
          {(c) => (
            <BranchSelect
              {...c}
              all={t('allBranches')}
              value={branchId}
              onChange={(value) => {
                setChosen(value);
                setOpen(null);
              }}
            />
          )}
        </Field>
      </div>
      <DataTable
        key={branchId}
        waiting={!orgReady}
        caption={t('warehouses.title')}
        columns={columns}
        queryKey={[...keys.warehouses, branchId]}
        fetchPage={fetchPage}
        getRowId={(w) => w.id}
        searchable={false}
        exportFileName={t('warehouses.exportFileName')}
      />
      {open ? <Locations key={open.id} warehouse={open} /> : null}
      <FormDialog
        open={editing !== null}
        title={editing && editing !== 'new' ? t('edit', { name: editing.name }) : t('warehouses.new')}
        description={t('warehouses.formDescription')}
        onClose={() => setEditing(null)}
      >
        <WarehouseForm existing={editing === 'new' ? null : editing} branchId={branchId} onDone={() => setEditing(null)} />
      </FormDialog>
    </>
  );
}
