import { useQuery } from '@tanstack/react-query';
import { Lock } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { fetchPeriods, periodsKey, permissions, useClosePeriod, useReopenPeriod, type Period } from './api';
import { usePermissions } from '@/shared/auth/me';
import { useFormat } from '@/shared/i18n/useFormat';
import { useActiveOrg } from '@/shared/layout/org';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { Button } from '@/shared/ui/button';
import { ErrorState } from '@/shared/ui/ErrorState';
import { Field } from '@/shared/ui/field';
import { FormDialog, FormShell, TextField } from '@/shared/ui/form-dialog';
import { Input } from '@/shared/ui/input';
import { Badge, Card, PageHeader, Spinner } from '@/shared/ui/misc';
import { toast } from '@/shared/ui/toast-store';

/** El mes siguiente al último cerrado, o el anterior al actual si no hay ninguno: "yyyy-MM". */
function nextMonth(periods: Period[]): string {
  const last = periods.find((p) => p.status === 'closed');
  if (last) {
    const [year, month] = last.endsOn.split('-').map(Number) as [number, number];
    return month === 12 ? `${year + 1}-01` : `${year}-${String(month + 1).padStart(2, '0')}`;
  }
  const now = new Date();
  now.setUTCDate(1);
  now.setUTCMonth(now.getUTCMonth() - 1);
  return now.toISOString().slice(0, 7);
}

/** Cierre de inventario por empresa: con el mes cerrado nadie registra movimientos con esa fecha. */
export function PeriodsPage() {
  const { t } = useTranslation('inventory');
  usePageTitle(t('periods.title'));
  const can = usePermissions();
  const format = useFormat();
  const company = useActiveOrg()?.company;
  const periods = useQuery({
    queryKey: [...periodsKey, company?.id],
    queryFn: ({ signal }) => fetchPeriods(company!.id, signal),
    enabled: Boolean(company),
  });
  const [closing, setClosing] = useState(false);
  const [reopening, setReopening] = useState<Period | null>(null);
  if (!company || periods.isPending) return <Spinner label={t('common:table.loading')} />;
  if (periods.isError) return <ErrorState error={periods.error} onRetry={() => void periods.refetch()} />;
  const lastClosed = periods.data.find((p) => p.status === 'closed');

  return (
    <>
      <PageHeader
        title={t('periods.title')}
        description={t('periods.description', { company: company.legalName })}
        actions={
          can(permissions.periodClose) ? (
            <Button onClick={() => setClosing(true)}>
              <Lock aria-hidden />
              {t('periods.close')}
            </Button>
          ) : null
        }
      />
      <Card className="overflow-x-auto">
        <table className="w-full text-sm">
          <caption className="sr-only">{t('periods.title')}</caption>
          <thead className="border-b border-border text-left">
            <tr>
              <th scope="col" className="py-2 pr-4 font-medium">{t('periods.month')}</th>
              <th scope="col" className="py-2 pr-4 font-medium">{t('periods.status')}</th>
              <th scope="col" className="py-2 pr-4 font-medium">{t('periods.closedAt')}</th>
              <th scope="col" className="py-2 pr-4 font-medium">{t('periods.reopenReason')}</th>
              <th scope="col" className="py-2 pr-4 font-medium">{t('periods.actions')}</th>
            </tr>
          </thead>
          <tbody>
            {periods.data.map((p) => (
              <tr key={p.id} className="border-b border-border last:border-0">
                <td className="py-2 pr-4">{format.date(p.startsOn, { year: 'numeric', month: 'long' })}</td>
                <td className="py-2 pr-4">
                  <Badge>{t(`periods.statuses.${p.status}`)}</Badge>
                </td>
                <td className="py-2 pr-4">{format.dateTime(p.closedAt)}</td>
                <td className="py-2 pr-4">{p.reopenReason ?? '—'}</td>
                <td className="py-2 pr-4">
                  {p.id === lastClosed?.id && can(permissions.periodReopen) ? (
                    <Button size="sm" variant="outline" onClick={() => setReopening(p)}>
                      {t('periods.reopen')}
                    </Button>
                  ) : null}
                </td>
              </tr>
            ))}
            {periods.data.length === 0 ? (
              <tr>
                <td colSpan={5} className="py-4 text-center text-muted-foreground">
                  {t('periods.empty')}
                </td>
              </tr>
            ) : null}
          </tbody>
        </table>
      </Card>
      <FormDialog open={closing} title={t('periods.close')} description={t('periods.closeDescription')} onClose={() => setClosing(false)}>
        <CloseForm companyId={company.id} suggested={nextMonth(periods.data)} onDone={() => setClosing(false)} />
      </FormDialog>
      <FormDialog open={reopening !== null} title={t('periods.reopen')} description={t('periods.reopenDescription')} onClose={() => setReopening(null)}>
        {reopening ? <ReopenForm period={reopening} onDone={() => setReopening(null)} /> : null}
      </FormDialog>
    </>
  );
}

function CloseForm({ companyId, suggested, onDone }: { companyId: string; suggested: string; onDone: () => void }) {
  const { t } = useTranslation('inventory');
  const close = useClosePeriod();
  const [month, setMonth] = useState(suggested);
  return (
    <FormShell
      error={close.error}
      disabled={!month || close.isPending}
      onSubmit={() =>
        close.mutate(
          { companyId, month: `${month}-01` },
          {
            onSuccess: () => {
              toast({ variant: 'success', title: t('periods.closed') });
              onDone();
            },
          },
        )
      }
    >
      <Field label={t('periods.month')}>{(c) => <Input {...c} type="month" value={month} onChange={(e) => setMonth(e.target.value)} />}</Field>
    </FormShell>
  );
}

function ReopenForm({ period, onDone }: { period: Period; onDone: () => void }) {
  const { t } = useTranslation('inventory');
  const reopen = useReopenPeriod();
  const [reason, setReason] = useState('');
  return (
    <FormShell
      error={reopen.error}
      disabled={!reason.trim() || reopen.isPending}
      onSubmit={() =>
        reopen.mutate(
          { companyId: period.companyId, month: period.startsOn, reason: reason.trim(), rowVersion: period.rowVersion },
          {
            onSuccess: () => {
              toast({ variant: 'success', title: t('periods.reopened') });
              onDone();
            },
          },
        )
      }
    >
      <TextField label={t('periods.reopenReason')} help={t('periods.reopenHelp')} value={reason} onChange={setReason} required maxLength={500} />
    </FormShell>
  );
}
