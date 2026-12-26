import { useId, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import type { ReportFilter } from './api';
import { useActiveOrg, useOrgContext } from '@/shared/layout/org';
import { Button } from '@/shared/ui/button';
import { DATE_PRESETS, presetRange } from '@/shared/ui/data-table/dates';
import { Input, NativeSelect } from '@/shared/ui/input';

export interface FilterProps {
  filter: ReportFilter;
  onChange: (patch: ReportFilter) => void;
}

/** Todos los filtros de un reporte, en una fila encima de la tabla. */
export function FilterBar({ children }: { children: ReactNode }) {
  const { t } = useTranslation('reports');
  return (
    <div className="mb-4 flex flex-wrap items-end gap-3" role="search" aria-label={t('filters.label')}>
      {children}
    </div>
  );
}

export function SelectFilter({ label, value, options, onChange }: {
  label: string;
  value: string;
  options: readonly { value: string; label: string }[];
  onChange: (value: string) => void;
}) {
  const id = useId();
  return (
    <div className="w-52">
      <label htmlFor={id} className="mb-1 block text-xs text-muted-foreground">{label}</label>
      <NativeSelect id={id} value={value} onChange={(e) => onChange(e.target.value)}>
        {options.map((o) => (
          <option key={o.value} value={o.value}>{o.label}</option>
        ))}
      </NativeSelect>
    </div>
  );
}

export function DateFilter({ label, value, onChange, min, max }: {
  label: string;
  value: string;
  onChange: (value: string) => void;
  min?: string | undefined;
  max?: string | undefined;
}) {
  const id = useId();
  return (
    <div className="w-40">
      <label htmlFor={id} className="mb-1 block text-xs text-muted-foreground">{label}</label>
      <Input id={id} type="date" value={value} min={min || undefined} max={max || undefined} onChange={(e) => onChange(e.target.value)} />
    </div>
  );
}

/** Desde y hasta, con los atajos de las demás listas. Vacías, el servidor usa lo que va del mes. */
export function PeriodFilter({ filter, onChange }: FilterProps) {
  const { t } = useTranslation('reports');
  const { from = '', to = '' } = filter;
  return (
    <>
      <DateFilter label={t('filters.from')} value={from} max={to} onChange={(value) => onChange({ from: value })} />
      <DateFilter label={t('filters.to')} value={to} min={from} onChange={(value) => onChange({ to: value })} />
      <div className="flex gap-1" role="group" aria-label={t('filters.presets')}>
        {DATE_PRESETS.map((preset) => {
          const range = presetRange(preset);
          const active = from === range.from && to === range.to;
          return (
            <Button key={preset} variant={active ? 'outline' : 'ghost'} size="sm" aria-pressed={active} onClick={() => onChange(range)}>
              {t(`common:table.preset.${preset}`)}
            </Button>
          );
        })}
      </div>
    </>
  );
}

/** Sucursal de la empresa activa; al cambiarla se olvida el almacén, que podría ser de otra. */
export function BranchFilter({ filter, onChange }: FilterProps) {
  const { t } = useTranslation('reports');
  const companyId = useActiveOrg()?.company.id;
  const branches = useOrgContext().data?.branches.filter((b) => b.companyId === companyId) ?? [];
  return (
    <SelectFilter
      label={t('filters.branch')}
      value={filter.branchId ?? ''}
      options={[{ value: '', label: t('filters.allBranches') }, ...branches.map((b) => ({ value: b.id, label: `${b.code} · ${b.name}` }))]}
      onChange={(branchId) => onChange({ branchId, warehouseId: '' })}
    />
  );
}

export function WarehouseFilter({ filter, onChange }: FilterProps) {
  const { t } = useTranslation('reports');
  const companyId = useActiveOrg()?.company.id;
  const org = useOrgContext().data;
  const branches = new Set(org?.branches.filter((b) => b.companyId === companyId && (!filter.branchId || b.id === filter.branchId)).map((b) => b.id));
  const warehouses = org?.warehouses.filter((w) => branches.has(w.branchId)) ?? [];
  return (
    <SelectFilter
      label={t('filters.warehouse')}
      value={filter.warehouseId ?? ''}
      options={[{ value: '', label: t('filters.allWarehouses') }, ...warehouses.map((w) => ({ value: w.id, label: `${w.code} · ${w.name}` }))]}
      onChange={(warehouseId) => onChange({ warehouseId })}
    />
  );
}
