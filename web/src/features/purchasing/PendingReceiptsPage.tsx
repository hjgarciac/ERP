import { Link } from '@tanstack/react-router';
import { useCallback, useMemo } from 'react';
import { useTranslation } from 'react-i18next';
import { fetchPendingReceipts, pendingReceiptsKey, type PurchaseSummary } from './api';
import { useFormat } from '@/shared/i18n/useFormat';
import { useActiveOrg, useOrgReady } from '@/shared/layout/org';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { Button } from '@/shared/ui/button';
import { DataTable } from '@/shared/ui/data-table/DataTable';
import type { DataTableColumn, DataTableQuery } from '@/shared/ui/data-table/types';
import { PageHeader } from '@/shared/ui/misc';

/** Órdenes de compra emitidas de la sucursal activa con algo por recibir: desde aquí se abre la recepción rápida. */
export function PendingReceiptsPage() {
  const { t } = useTranslation('purchasing');
  usePageTitle(t('pending.title'));
  const format = useFormat();
  const branchId = useActiveOrg()?.branch?.id;
  const orgReady = useOrgReady();
  const fetchPage = useCallback((query: DataTableQuery, signal: AbortSignal) => fetchPendingReceipts(branchId, query, signal), [branchId]);

  const columns = useMemo<DataTableColumn<PurchaseSummary>[]>(() => {
    const number = (o: PurchaseSummary) => o.number ?? '—';
    const progress = (o: PurchaseSummary) => {
      const ordered = Number(o.ordered ?? 0);
      return ordered > 0 ? Math.min(100, Math.round((Number(o.received ?? 0) / ordered) * 100)) : 0;
    };
    return [
      { id: 'number', header: t('pending.number'), cell: number, csv: number },
      { id: 'supplier', header: t('pending.supplier'), cell: (o) => o.supplierName ?? '—', csv: (o) => o.supplierName ?? '' },
      {
        id: 'date',
        header: t('pending.date'),
        cell: (o) => (o.documentDate ? format.date(o.documentDate) : '—'),
        csv: (o) => o.documentDate ?? '',
      },
      {
        id: 'total',
        header: t('pending.total'),
        align: 'end',
        cell: (o) => format.money(o.total, o.currency),
        csv: (o) => String(o.total),
      },
      {
        id: 'progress',
        header: t('pending.progress'),
        cell: (o) => (
          <div className="flex items-center gap-2">
            <progress className="h-2 w-24" max={100} value={progress(o)} aria-label={t('pending.progressOf', { number: number(o) })} />
            <span className="tabular-nums text-muted-foreground">{`${progress(o)} %`}</span>
          </div>
        ),
        csv: (o) => progress(o),
      },
      {
        id: 'pendingLines',
        header: t('pending.pendingLines'),
        align: 'end',
        cell: (o) => format.quantity(o.pendingLines ?? 0),
        csv: (o) => Number(o.pendingLines ?? 0),
      },
      {
        id: 'actions',
        header: t('pending.actions'),
        cell: (o) => (
          <Button asChild size="sm">
            <Link to="/purchasing/quick-receipt" search={{ order: o.id }} aria-label={t('pending.receiveOne', { number: number(o) })}>
              {t('pending.receive')}
            </Link>
          </Button>
        ),
      },
    ];
  }, [t, format]);

  return (
    <>
      <PageHeader title={t('pending.title')} description={t('pending.description')} />
      <DataTable
        key={branchId ?? ''}
        waiting={!orgReady}
        caption={t('pending.title')}
        columns={columns}
        queryKey={pendingReceiptsKey(branchId)}
        fetchPage={fetchPage}
        getRowId={(o) => o.id}
        searchable={false}
        exportFileName="pendientes-por-recibir"
      />
    </>
  );
}
