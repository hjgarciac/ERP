import { useCallback, useState } from 'react';
import type { ReportFilter } from './api';
import { presetRange } from '@/shared/ui/data-table/dates';

/** Filtros de un reporte. Los de periodo abren con lo que va del mes. */
export function useReportFilter(initial: ReportFilter | 'month' = {}) {
  const [filter, setFilter] = useState<ReportFilter>(() => (initial === 'month' ? presetRange('month') : initial));
  const change = useCallback((patch: ReportFilter) => setFilter((current) => ({ ...current, ...patch })), []);
  return [filter, change] as const;
}
