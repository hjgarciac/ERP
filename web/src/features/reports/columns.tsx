import { useMemo } from 'react';
import { useTranslation } from 'react-i18next';
import { useFormat } from '@/shared/i18n/useFormat';
import { useActiveOrg } from '@/shared/layout/org';
import { cn } from '@/shared/lib/cn';
import type { DataTableColumn } from '@/shared/ui/data-table/types';

type Decimal = number | string | null | undefined;

/** Columnas de cifras con el mismo aspecto en todos los reportes. Los importes van en la moneda de la empresa. */
export function useReportColumns() {
  const { t } = useTranslation('reports');
  const format = useFormat();
  const currency = useActiveOrg()?.company.baseCurrency ?? '';
  return useMemo(() => {
    const money = (value: Decimal) => (value == null ? '—' : currency ? format.money(value, currency) : format.number(value));
    const quantity = (value: Decimal) => (value == null ? '—' : format.quantity(value));
    const figure =
      (show: (value: Decimal) => string) =>
      <T,>(id: string, read: (row: T) => Decimal, strong = false): DataTableColumn<T> => ({
        id,
        header: t(`columns.${id}`),
        align: 'end',
        cell: (row) => {
          const value = read(row);
          return <span className={cn('whitespace-nowrap', strong && 'font-semibold', String(value).startsWith('-') && 'text-destructive')}>{show(value)}</span>;
        },
        csv: (row) => {
          const value = read(row);
          return value == null ? null : { decimal: String(value) };
        },
      });
    const text = <T,>(id: string, read: (row: T) => string | null | undefined, className?: string): DataTableColumn<T> => ({
      id,
      header: t(`columns.${id}`),
      cell: (row) => <span className={className}>{read(row) ?? '—'}</span>,
      csv: (row) => read(row) ?? '',
    });
    return {
      money,
      quantity,
      moneyColumn: figure(money),
      quantityColumn: figure(quantity),
      text,
      code: <T,>(id: string, read: (row: T) => string | null | undefined) => text(id, read, 'font-mono text-xs whitespace-nowrap'),
    };
  }, [t, format, currency]);
}
