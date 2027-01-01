import { Pencil, Plus, TriangleAlert } from 'lucide-react';
import { useCallback, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { fetchSeries, keys, nextNumberText, permissions, useNumberingAlerts, type NumberingSeries } from './api';
import { FormDialog } from '@/shared/ui/form-dialog';
import { SeriesForm } from './SeriesForm';
import { BranchSelect } from './StructureForms';
import { usePermissions } from '@/shared/auth/me';
import { todayIn } from '@/shared/i18n/today';
import { useFormat } from '@/shared/i18n/useFormat';
import { useActiveOrg, useOrgContext, useOrgReady } from '@/shared/layout/org';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { Button } from '@/shared/ui/button';
import { DataTable } from '@/shared/ui/data-table/DataTable';
import type { DataTableColumn, DataTableQuery } from '@/shared/ui/data-table/types';
import { Field } from '@/shared/ui/field';
import { Badge, Card, PageHeader } from '@/shared/ui/misc';

/** Series de numeración y las que hay que renovar o ampliar. */
export function NumberingPage() {
  const { t } = useTranslation('organization');
  const format = useFormat();
  const canManage = usePermissions()(permissions.numberingManage);
  const context = useOrgContext().data;
  const active = useActiveOrg();
  const alerts = useNumberingAlerts().data ?? [];
  const [chosen, setChosen] = useState<string | null>(null);
  const branchId = chosen ?? active?.branch?.id ?? '';
  const orgReady = useOrgReady();
  const [editing, setEditing] = useState<NumberingSeries | 'new' | null>(null);
  const fetchPage = useCallback((query: DataTableQuery, signal: AbortSignal) => fetchSeries(branchId, query, signal), [branchId]);
  usePageTitle(t('numbering.title'));

  const text = useMemo(() => {
    const branchOf = (s: NumberingSeries) => context?.branches.find((b) => b.id === s.branchId)?.name ?? '—';
    const until = (s: NumberingSeries) => (s.validTo ? format.date(s.validTo) : t('numbering.noEnd'));
    return {
      branchOf,
      // El periodo es el de hoy en la sucursal, que es cuando se emitiría.
      next: (s: NumberingSeries) => nextNumberText(s, todayIn(context?.branches.find((b) => b.id === s.branchId)?.timeZone ?? 'UTC')),
      documentType: (code: string) => t(`documentTypes.${code}`, { defaultValue: code }),
      range: (s: NumberingSeries) => `${format.number(s.rangeFrom)} – ${s.rangeTo === null ? t('numbering.noEnd') : format.number(s.rangeTo)}`,
      validity: (s: NumberingSeries) => `${format.date(s.validFrom)} – ${until(s)}`,
      alert: (s: NumberingSeries) =>
        s.alerts
          .map((alert) => t(`numbering.alerts.${alert}`, { date: until(s), count: Number(s.remaining ?? 0), remaining: format.number(s.remaining ?? 0) }))
          .join(' '),
    };
  }, [t, format, context]);

  const columns = useMemo<DataTableColumn<NumberingSeries>[]>(
    () => [
      { id: 'code', header: t('code'), cell: (s) => s.code, csv: (s) => s.code },
      { id: 'documentType', header: t('numbering.documentType'), cell: (s) => text.documentType(s.documentType), csv: (s) => s.documentType },
      { id: 'branch', header: t('warehouses.branch'), cell: text.branchOf, csv: text.branchOf },
      { id: 'next', header: t('numbering.next'), cell: text.next, csv: text.next },
      { id: 'range', header: t('numbering.range'), cell: text.range, csv: (s) => `${String(s.rangeFrom)}-${String(s.rangeTo ?? '')}` },
      { id: 'validity', header: t('numbering.validity'), cell: text.validity, csv: (s) => `${s.validFrom}/${s.validTo ?? ''}` },
      {
        id: 'status',
        header: t('status'),
        cell: (s) => (
          <span className="flex flex-wrap gap-1">
            <Badge>{t(s.isActive ? 'isActive' : 'isInactive')}</Badge>
            {s.alerts.map((alert) => (
              <Badge key={alert} className="border-destructive text-destructive">
                {t(`numbering.alertBadges.${alert}`)}
              </Badge>
            ))}
          </span>
        ),
      },
      ...(canManage
        ? [
            {
              id: 'actions',
              header: t('actions'),
              align: 'end' as const,
              cell: (s: NumberingSeries) => (
                <Button variant="ghost" size="icon" aria-label={t('edit', { name: s.code })} onClick={() => setEditing(s)}>
                  <Pencil aria-hidden />
                </Button>
              ),
            },
          ]
        : []),
    ],
    [t, text, canManage],
  );

  return (
    <>
      <PageHeader
        title={t('numbering.title')}
        description={t('numbering.description')}
        actions={
          canManage ? (
            <Button onClick={() => setEditing('new')}>
              <Plus aria-hidden />
              {t('numbering.new')}
            </Button>
          ) : null
        }
      />
      {alerts.length > 0 ? (
        <Card className="mb-6" aria-labelledby="numbering-alerts">
          <h2 id="numbering-alerts" className="flex items-center gap-2 text-sm font-semibold">
            <TriangleAlert className="size-4 text-destructive" aria-hidden />
            {t('numbering.alertsTitle')}
          </h2>
          <ul className="mt-2 space-y-1 text-sm">
            {alerts.map((s) => (
              <li key={s.id}>
                <span className="font-medium">
                  {s.code} · {text.branchOf(s)}
                </span>
                : {text.alert(s)}
              </li>
            ))}
          </ul>
        </Card>
      ) : null}
      <div className="mb-4 max-w-sm">
        <Field label={t('warehouses.branch')}>
          {(c) => <BranchSelect {...c} all={t('allBranches')} value={branchId} onChange={setChosen} />}
        </Field>
      </div>
      <DataTable
        key={branchId}
        waiting={!orgReady}
        caption={t('numbering.title')}
        columns={columns}
        queryKey={[...keys.series, 'list', branchId]}
        fetchPage={fetchPage}
        getRowId={(s) => s.id}
        searchable={false}
        exportFileName={t('numbering.exportFileName')}
      />
      <FormDialog
        open={editing !== null}
        title={editing && editing !== 'new' ? t('edit', { name: editing.code }) : t('numbering.new')}
        description={t(editing && editing !== 'new' && editing.inUse ? 'numbering.inUseDescription' : 'numbering.formDescription')}
        onClose={() => setEditing(null)}
      >
        <SeriesForm existing={editing === 'new' ? null : editing} branchId={branchId} onDone={() => setEditing(null)} />
      </FormDialog>
    </>
  );
}
