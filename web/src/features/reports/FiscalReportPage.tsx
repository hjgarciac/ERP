import { useMemo } from 'react';
import { useTranslation } from 'react-i18next';
import type { FiscalRow } from './api';
import { useReportColumns } from './columns';
import { BranchFilter, FilterBar, PeriodFilter } from './filters';
import { ReportScreen, ReportTable } from './ReportTable';
import { useReportFilter } from './useReportFilter';
import type { DataTableColumn } from '@/shared/ui/data-table/types';

/** Cuántos documentos electrónicos hay en cada estado de transmisión. */
export function FiscalReportPage() {
  const { t } = useTranslation('reports');
  const [filter, change] = useReportFilter('month');
  const { quantityColumn, text } = useReportColumns();
  const columns = useMemo<DataTableColumn<FiscalRow>[]>(
    () => [
      text('documentType', (r) => t(`organization:documentTypes.${r.documentType}`, { defaultValue: r.documentType })),
      text('status', (r) => t(`fiscal:status.${r.status}`, { defaultValue: r.status })),
      quantityColumn('documents', (r) => r.documents, true),
      quantityColumn('inContingency', (r) => r.inContingency),
    ],
    [t, quantityColumn, text],
  );
  return (
    <ReportScreen
      report="fiscal-documents"
      filters={
        <FilterBar>
          <BranchFilter filter={filter} onChange={change} />
          <PeriodFilter filter={filter} onChange={change} />
        </FilterBar>
      }
    >
      <ReportTable report="fiscal-documents" filter={filter} columns={columns} getRowId={(r) => `${r.documentType}-${r.status}`} />
    </ReportScreen>
  );
}
