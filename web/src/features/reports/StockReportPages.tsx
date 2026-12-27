import { useMemo } from 'react';
import { useTranslation } from 'react-i18next';
import type { MovementsRow, ReplenishmentRow, TurnoverRow, ValuationRow } from './api';
import { useReportColumns } from './columns';
import { BranchFilter, DateFilter, FilterBar, PeriodFilter, SelectFilter, WarehouseFilter } from './filters';
import { ReportScreen, ReportTable } from './ReportTable';
import { useReportFilter } from './useReportFilter';
import { useUnitName } from '@/features/catalog/api';
import { todayIn } from '@/shared/i18n/today';
import { useFormat } from '@/shared/i18n/useFormat';
import type { DataTableColumn } from '@/shared/ui/data-table/types';

/** Cantidad y valor de las existencias al cierre de un día. */
export function StockValuationPage() {
  const { t } = useTranslation('reports');
  const format = useFormat();
  const unitName = useUnitName();
  const [filter, change] = useReportFilter({ asOf: todayIn(format.timeZone) });
  const byWarehouse = filter.groupBy === 'warehouse';
  const { money, moneyColumn, quantityColumn, text, code } = useReportColumns();
  const columns = useMemo<DataTableColumn<ValuationRow>[]>(
    () =>
      byWarehouse
        ? [code('code', (r) => r.code), text('warehouse', (r) => r.name), moneyColumn('value', (r) => r.value, true)]
        : [
            code('sku', (r) => r.code),
            text('product', (r) => r.name),
            quantityColumn('quantity', (r) => r.quantity),
            text('unit', (r) => (r.unit ? unitName(r.unit) : null)),
            moneyColumn('unitCost', (r) => r.unitCost),
            moneyColumn('value', (r) => r.value, true),
          ],
    [byWarehouse, unitName, moneyColumn, quantityColumn, text, code],
  );
  return (
    <ReportScreen
      report="stock-valuation"
      filters={
        <FilterBar>
          <SelectFilter
            label={t('filters.groupBy')}
            value={filter.groupBy ?? 'product'}
            options={(['product', 'warehouse'] as const).map((g) => ({ value: g, label: t(`stock-valuation.groupBy.${g}`) }))}
            onChange={(groupBy) => change({ groupBy })}
          />
          <BranchFilter filter={filter} onChange={change} />
          <WarehouseFilter filter={filter} onChange={change} />
          <DateFilter label={t('filters.asOf')} value={filter.asOf ?? ''} onChange={(asOf) => change({ asOf })} />
        </FilterBar>
      }
    >
      <ReportTable
        report="stock-valuation"
        filter={filter}
        columns={columns}
        getRowId={(r) => r.id}
        totals={(s) => [
          { label: t('columns.value'), value: money(s.value) },
          { label: t(byWarehouse ? 'columns.warehouses' : 'columns.products'), value: format.number(s.rows) },
        ]}
      />
    </ReportScreen>
  );
}

const kinds = ['opening_balance', 'purchase_receipt', 'purchase_return', 'sale', 'sale_return', 'transfer_in', 'transfer_out', 'adjustment'] as const;

/** Entradas y salidas de cada tipo o, eligiendo uno, las de cada producto. */
export function StockMovementsPage() {
  const { t } = useTranslation('reports');
  const format = useFormat();
  const unitName = useUnitName();
  const [filter, change] = useReportFilter('month');
  const byProduct = Boolean(filter.kind);
  const { money, moneyColumn, quantityColumn, text, code } = useReportColumns();
  const columns = useMemo<DataTableColumn<MovementsRow>[]>(() => {
    const movements = quantityColumn<MovementsRow>('movements', (r) => r.movements);
    const values = [moneyColumn<MovementsRow>('valueIn', (r) => r.valueIn), moneyColumn<MovementsRow>('valueOut', (r) => r.valueOut)];
    return byProduct
      ? [
          code('sku', (r) => r.sku),
          text('product', (r) => r.name),
          movements,
          quantityColumn('quantityIn', (r) => r.quantityIn),
          quantityColumn('quantityOut', (r) => r.quantityOut),
          text('unit', (r) => (r.unit ? unitName(r.unit) : null)),
          ...values,
        ]
      : [text('kind', (r) => t(`inventory:kinds.${r.kind}`, { defaultValue: r.kind })), movements, ...values];
  }, [byProduct, t, unitName, moneyColumn, quantityColumn, text, code]);
  return (
    <ReportScreen
      report="stock-movements"
      filters={
        <FilterBar>
          <SelectFilter
            label={t('filters.kind')}
            value={filter.kind ?? ''}
            options={[{ value: '', label: t('filters.allKinds') }, ...kinds.map((k) => ({ value: k, label: t(`inventory:kinds.${k}`) }))]}
            onChange={(kind) => change({ kind })}
          />
          <BranchFilter filter={filter} onChange={change} />
          <WarehouseFilter filter={filter} onChange={change} />
          <PeriodFilter filter={filter} onChange={change} />
        </FilterBar>
      }
    >
      <ReportTable
        report="stock-movements"
        filter={filter}
        columns={columns}
        getRowId={(r) => r.productId ?? r.kind}
        totals={(s) => [
          { label: t('columns.valueIn'), value: money(s.valueIn) },
          { label: t('columns.valueOut'), value: money(s.valueOut) },
          { label: t('columns.movements'), value: format.number(s.movements) },
        ]}
      />
    </ReportScreen>
  );
}

/** Qué tan rápido se venden las existencias. */
export function TurnoverPage() {
  const { t } = useTranslation('reports');
  const unitName = useUnitName();
  const [filter, change] = useReportFilter('month');
  const { money, quantity, moneyColumn, quantityColumn, text, code } = useReportColumns();
  const columns = useMemo<DataTableColumn<TurnoverRow>[]>(
    () => [
      code('sku', (r) => r.sku),
      text('product', (r) => r.name),
      quantityColumn('sold', (r) => r.sold),
      text('unit', (r) => (r.unit ? unitName(r.unit) : null)),
      moneyColumn('cost', (r) => r.cost),
      quantityColumn('averageQuantity', (r) => r.averageQuantity),
      moneyColumn('averageValue', (r) => r.averageValue),
      quantityColumn('turnover', (r) => r.turnover, true),
      quantityColumn('daysOfStock', (r) => r.daysOfStock),
    ],
    [unitName, moneyColumn, quantityColumn, text, code],
  );
  return (
    <ReportScreen
      report="turnover"
      filters={
        <FilterBar>
          <SelectFilter
            label={t('filters.order')}
            value={filter.order ?? 'fastest'}
            options={(['fastest', 'slowest'] as const).map((o) => ({ value: o, label: t(`turnover.order.${o}`) }))}
            onChange={(order) => change({ order })}
          />
          <BranchFilter filter={filter} onChange={change} />
          <WarehouseFilter filter={filter} onChange={change} />
          <PeriodFilter filter={filter} onChange={change} />
        </FilterBar>
      }
    >
      <ReportTable
        report="turnover"
        filter={filter}
        columns={columns}
        getRowId={(r) => r.productId}
        totals={(s) => [
          { label: t('columns.turnover'), value: quantity(s.turnover) },
          { label: t('columns.daysOfStock'), value: quantity(s.daysOfStock) },
          { label: t('columns.cost'), value: money(s.cost) },
          { label: t('columns.averageValue'), value: money(s.averageValue) },
        ]}
      />
    </ReportScreen>
  );
}

/** Lo que está por debajo de su mínimo o por encima de su máximo, y cuánto pedir. */
export function ReplenishmentPage() {
  const { t } = useTranslation('reports');
  const unitName = useUnitName();
  const [filter, change] = useReportFilter();
  const { quantityColumn, text, code } = useReportColumns();
  const columns = useMemo<DataTableColumn<ReplenishmentRow>[]>(
    () => [
      code('sku', (r) => r.sku),
      text('product', (r) => r.name),
      text('warehouse', (r) => (r.warehouseCode ? `${r.warehouseCode} · ${r.warehouseName ?? ''}` : null)),
      quantityColumn('minQuantity', (r) => r.minQuantity),
      quantityColumn('maxQuantity', (r) => r.maxQuantity),
      quantityColumn('onHand', (r) => r.onHand),
      quantityColumn('available', (r) => r.available),
      quantityColumn('inTransit', (r) => r.inTransit),
      quantityColumn('onOrder', (r) => r.onOrder),
      quantityColumn('suggested', (r) => r.suggested, true),
      text('unit', (r) => (r.unit ? unitName(r.unit) : null)),
    ],
    [unitName, quantityColumn, text, code],
  );
  return (
    <ReportScreen
      report="replenishment"
      filters={
        <FilterBar>
          <SelectFilter
            label={t('filters.status')}
            value={filter.status ?? 'below_min'}
            options={(['below_min', 'above_max', 'all'] as const).map((s) => ({ value: s, label: t(`replenishment.status.${s}`) }))}
            onChange={(status) => change({ status })}
          />
          <BranchFilter filter={filter} onChange={change} />
          <WarehouseFilter filter={filter} onChange={change} />
        </FilterBar>
      }
    >
      <ReportTable report="replenishment" filter={filter} columns={columns} getRowId={(r) => `${r.productId}-${r.warehouseId}`} />
    </ReportScreen>
  );
}
