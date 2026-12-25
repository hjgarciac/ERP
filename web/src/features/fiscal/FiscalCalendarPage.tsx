import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useFiscalCalendar, type FiscalDeadline } from './api';
import { todayIn } from '@/shared/i18n/today';
import { useFormat } from '@/shared/i18n/useFormat';
import { useActiveOrg } from '@/shared/layout/org';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { ErrorState } from '@/shared/ui/ErrorState';
import { TextField } from '@/shared/ui/form-dialog';
import { Badge, Card, PageHeader, Spinner } from '@/shared/ui/misc';

const DAYS_AHEAD = 90;

const plusDays = (date: string, days: number) => new Date(Date.parse(`${date}T00:00:00Z`) + days * 86_400_000).toISOString().slice(0, 10);

export function FiscalCalendarPage() {
  const { t } = useTranslation('fiscal');
  usePageTitle(t('calendar.title'));
  const company = useActiveOrg()?.company;
  return (
    <>
      <PageHeader title={t('calendar.title')} description={t('calendar.description')} />
      {company ? <Deadlines key={company.id} companyId={company.id} /> : <p className="text-sm text-muted-foreground">{t('calendar.noCompany')}</p>}
    </>
  );
}

function Deadlines({ companyId }: { companyId: string }) {
  const { t } = useTranslation('fiscal');
  const format = useFormat();
  const [from, setFrom] = useState(() => todayIn(format.timeZone));
  const [to, setTo] = useState(() => plusDays(todayIn(format.timeZone), DAYS_AHEAD));
  const calendar = useFiscalCalendar(companyId, from, to);
  return (
    <Card className="space-y-4">
      <div className="grid gap-4 sm:grid-cols-3">
        <TextField label={t('calendar.from')} type="date" value={from} onChange={setFrom} />
        <TextField label={t('calendar.to')} type="date" value={to} onChange={setTo} />
      </div>
      {calendar.isLoading ? <Spinner label={t('common:table.loading')} /> : null}
      {calendar.isError ? <ErrorState error={calendar.error} onRetry={() => void calendar.refetch()} /> : null}
      {calendar.data?.items.length === 0 ? <p className="text-sm text-muted-foreground">{t('calendar.empty')}</p> : null}
      {calendar.data && calendar.data.items.length > 0 ? (
        <div className="overflow-x-auto">
          <table className="w-full text-sm">
            <caption className="sr-only">{t('calendar.title')}</caption>
            <thead>
              <tr className="border-b text-left text-muted-foreground">
                <th scope="col" className="py-2 pr-3 font-medium">{t('calendar.dueDate')}</th>
                <th scope="col" className="py-2 pr-3 font-medium">{t('calendar.obligation')}</th>
                <th scope="col" className="py-2 pr-3 font-medium">{t('calendar.period')}</th>
                <th scope="col" className="py-2 font-medium">{t('calendar.status')}</th>
              </tr>
            </thead>
            <tbody>
              {calendar.data.items.map((d) => (
                <tr key={`${d.obligation}|${d.periodStart}|${d.dueDate}`} className="border-b last:border-0">
                  <td className="py-2 pr-3 whitespace-nowrap">{format.date(d.dueDate)}</td>
                  <td className="py-2 pr-3">{d.name}</td>
                  <td className="py-2 pr-3 whitespace-nowrap">
                    {format.date(d.periodStart)} – {format.date(d.periodEnd)}
                  </td>
                  <td className="py-2">
                    <DaysLeft deadline={d} />
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      ) : null}
      <p className="text-sm text-muted-foreground">{t('calendar.disclaimer')}</p>
    </Card>
  );
}

function DaysLeft({ deadline }: { deadline: FiscalDeadline }) {
  const { t } = useTranslation('fiscal');
  const days = Number(deadline.daysLeft);
  if (days < 0) return <span className="text-muted-foreground">{t('calendar.overdue', { count: -days })}</span>;
  const text = days === 0 ? t('calendar.dueToday') : t('calendar.daysLeft', { count: days });
  return deadline.alert ? <Badge className="border-destructive text-destructive">{text}</Badge> : <span>{text}</span>;
}
