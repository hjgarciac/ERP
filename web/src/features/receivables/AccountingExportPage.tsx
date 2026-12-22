import { useQuery } from '@tanstack/react-query';
import { Download, Pencil, Plus } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { exportPath, fetchLayouts, layoutsKey, permissions, useRunRevaluation, type ExportLayout } from './api';
import { ExportLayoutForm } from './ExportLayoutForm';
import { previousMonth } from './helpers';
import { downloadFile } from '@/features/data-transfer/api';
import { useIdempotentMutation } from '@/shared/api/useIdempotentMutation';
import { usePermissions } from '@/shared/auth/me';
import { todayIn } from '@/shared/i18n/today';
import { useFormat } from '@/shared/i18n/useFormat';
import { useActiveOrg, type OrgCompany } from '@/shared/layout/org';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { Button } from '@/shared/ui/button';
import { ConfirmDialog } from '@/shared/ui/confirm-dialog';
import { ErrorState } from '@/shared/ui/ErrorState';
import { CheckboxField, Field } from '@/shared/ui/field';
import { FormDialog, TextField } from '@/shared/ui/form-dialog';
import { NativeSelect } from '@/shared/ui/input';
import { Card, PageHeader } from '@/shared/ui/misc';
import { toast } from '@/shared/ui/toast-store';

/** Lo del cierre de mes: revaluar los saldos en divisa y sacar el archivo de movimientos para el software contable. */
export function AccountingExportPage() {
  const { t } = useTranslation('receivables');
  usePageTitle(t('accounting.title'));
  const can = usePermissions();
  const company = useActiveOrg()?.company;
  return (
    <>
      <PageHeader title={t('accounting.title')} description={t('accounting.description')} />
      {company ? (
        <div className="space-y-4">
          {can(permissions.revaluationCreate) ? <RevaluationCard key={`r-${company.id}`} company={company} /> : null}
          <ExportCard key={company.id} company={company} />
        </div>
      ) : (
        <p className="text-sm text-muted-foreground">{t('accounting.noCompany')}</p>
      )}
    </>
  );
}

function RevaluationCard({ company }: { company: OrgCompany }) {
  const { t } = useTranslation('receivables');
  const format = useFormat();
  const [asOf, setAsOf] = useState(() => previousMonth(todayIn(format.timeZone)).to);
  const [confirming, setConfirming] = useState(false);
  const run = useRunRevaluation();
  return (
    <Card className="space-y-3">
      <h2 className="font-medium">{t('revaluation.title')}</h2>
      <p className="text-sm text-muted-foreground">{t('revaluation.description', { currency: company.baseCurrency })}</p>
      <div className="flex flex-wrap items-end gap-3">
        <TextField label={t('revaluation.asOf')} type="date" value={asOf} onChange={setAsOf} />
        <Button variant="outline" disabled={asOf === '' || run.isPending} onClick={() => setConfirming(true)}>
          {t('revaluation.run')}
        </Button>
      </div>
      {run.error ? <ErrorState error={run.error} /> : null}
      {run.data ? (
        <p role="status" className="text-sm">
          {t('revaluation.done', { count: Number(run.data.lines), difference: format.money(run.data.difference, company.baseCurrency) })}
        </p>
      ) : null}
      <ConfirmDialog
        open={confirming}
        onOpenChange={setConfirming}
        title={t('revaluation.title')}
        description={asOf ? t('revaluation.confirm', { company: company.legalName, date: format.date(asOf) }) : ''}
        confirmLabel={t('revaluation.run')}
        onConfirm={() => run.mutate({ companyId: company.id, asOf })}
      />
    </Card>
  );
}

function ExportCard({ company }: { company: OrgCompany }) {
  const { t } = useTranslation('receivables');
  const format = useFormat();
  const can = usePermissions();
  const canConfigure = can(permissions.accountingConfigure);
  const [period, setPeriod] = useState(() => previousMonth(todayIn(format.timeZone)));
  const [code, setCode] = useState('');
  const [allowUnmapped, setAllowUnmapped] = useState(false);
  const [editing, setEditing] = useState<ExportLayout | 'new' | null>(null);
  const layouts = useQuery({ queryKey: layoutsKey, queryFn: ({ signal }) => fetchLayouts(signal) });
  const layout = layouts.data?.find((l) => l.code === code) ?? null;
  // Solo lee, pero la dispara un botón: una mutación da el estado y el error sin guardar el archivo en caché.
  const download = useIdempotentMutation({
    meta: { suppressErrorToast: true },
    mutationFn: ({ path, name }: { path: string; name: string }) => downloadFile(path, name),
    onSuccess: () => toast({ variant: 'success', title: t('accounting.downloaded') }),
  });
  const { from, to } = period;
  return (
    <Card className="space-y-4">
      <h2 className="font-medium">{t('accounting.exportTitle')}</h2>
      <div className="grid gap-4 sm:grid-cols-3">
        <TextField label={t('accounting.from')} type="date" value={from} onChange={(value) => setPeriod({ ...period, from: value })} />
        <TextField label={t('accounting.to')} type="date" value={to} onChange={(value) => setPeriod({ ...period, to: value })} />
        <Field label={t('accounting.layout')} help={t('accounting.layoutHelp')}>
          {(c) => (
            <NativeSelect {...c} value={code} onChange={(e) => setCode(e.target.value)}>
              <option value="">{t('accounting.defaultLayout')}</option>
              {layouts.data?.map((l) => (
                <option key={l.code} value={l.code}>
                  {l.name}
                </option>
              ))}
            </NativeSelect>
          )}
        </Field>
      </div>
      {layouts.isError ? <ErrorState error={layouts.error} onRetry={() => void layouts.refetch()} /> : null}
      {layout ? (
        <CheckboxField label={t('accounting.allowUnmapped')} help={t('accounting.allowUnmappedHelp')} checked={allowUnmapped} onChange={setAllowUnmapped} />
      ) : null}
      {download.error ? <ErrorState error={download.error} /> : null}
      <div className="flex flex-wrap justify-end gap-2">
        {canConfigure ? (
          <>
            {layout ? (
              <Button variant="outline" onClick={() => setEditing(layout)}>
                <Pencil aria-hidden />
                {t('accounting.editLayout')}
              </Button>
            ) : null}
            <Button variant="outline" onClick={() => setEditing('new')}>
              <Plus aria-hidden />
              {t('accounting.newLayout')}
            </Button>
          </>
        ) : null}
        <Button
          disabled={from === '' || to === '' || from > to || download.isPending}
          onClick={() =>
            download.mutate({
              path: exportPath({ companyId: company.id, from, to, layout: code, allowUnmapped: layout !== null && allowUnmapped }),
              name: `movimientos-${from}-${to}.csv`,
            })
          }
        >
          <Download aria-hidden />
          {t('accounting.download')}
        </Button>
      </div>
      <FormDialog
        open={editing !== null}
        title={t(editing === 'new' ? 'accounting.newLayout' : 'accounting.editLayout')}
        description={t('layout.description')}
        onClose={() => setEditing(null)}
        wide
      >
        {editing ? (
          <ExportLayoutForm
            layout={editing === 'new' ? null : editing}
            onSaved={(saved) => {
              setCode(saved.code);
              setEditing(null);
              toast({ variant: 'success', title: t('layout.saved', { name: saved.name }) });
            }}
          />
        ) : null}
      </FormDialog>
    </Card>
  );
}
