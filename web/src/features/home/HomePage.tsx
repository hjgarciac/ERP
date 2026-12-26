import { useAuth } from 'react-oidc-context';
import { useTranslation } from 'react-i18next';
import { Dashboard } from '@/features/reports/Dashboard';
import { permissions as reportsPermissions } from '@/features/reports/api';
import { userDisplay } from '@/shared/auth/claims';
import { useMe, usePermissions } from '@/shared/auth/me';
import { useFormat } from '@/shared/i18n/useFormat';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { ErrorState } from '@/shared/ui/ErrorState';
import { Card, PageHeader, Spinner } from '@/shared/ui/misc';

export function HomePage() {
  const { t } = useTranslation();
  const auth = useAuth();
  const format = useFormat();
  const user = userDisplay(auth.user);
  usePageTitle(t('nav.home'));

  const me = useMe();
  const canSeeDashboard = usePermissions()(reportsPermissions.dashboardRead);

  const sampleInstant = '2026-12-31T23:30:00Z';

  return (
    <>
      <PageHeader title={t('home.welcome', { name: user.name })} description={t('home.description')} />
      {canSeeDashboard ? <Dashboard /> : null}
      <div className="grid gap-4 lg:grid-cols-2">
        <Card aria-labelledby="home-identity">
          <h2 id="home-identity" className="mb-3 font-semibold">
            {t('home.identity.title')}
          </h2>
          {me.isPending ? (
            <Spinner label={t('table.loading')} />
          ) : me.isError && !me.data ? (
            <ErrorState error={me.error} onRetry={() => void me.refetch()} />
          ) : (
            <dl className="grid grid-cols-[auto_1fr] gap-x-4 gap-y-2 text-sm">
              <dt className="text-muted-foreground">{t('home.identity.username')}</dt>
              <dd>{me.data.username ?? '—'}</dd>
              <dt className="text-muted-foreground">{t('home.identity.userId')}</dt>
              <dd className="font-mono text-xs break-all">{me.data.userId}</dd>
              <dt className="text-muted-foreground">{t('home.identity.tenantId')}</dt>
              <dd className="font-mono text-xs break-all" data-testid="tenant-id">
                {me.data.tenantId}
              </dd>
            </dl>
          )}
          <p className="mt-3 text-xs text-muted-foreground">{t('home.identity.note')}</p>
        </Card>

        <Card aria-labelledby="home-format">
          <h2 id="home-format" className="mb-3 font-semibold">
            {t('home.format.title')}
          </h2>
          <dl className="grid grid-cols-[auto_1fr] gap-x-4 gap-y-2 text-sm">
            <dt className="text-muted-foreground">{t('home.format.language')}</dt>
            <dd>{format.locale}</dd>
            <dt className="text-muted-foreground">{t('home.format.timeZone')}</dt>
            <dd>{format.timeZone}</dd>
            <dt className="text-muted-foreground">{t('home.format.number')}</dt>
            <dd className="tabular-nums">{format.quantity('1234567.891234')}</dd>
            <dt className="text-muted-foreground">{t('home.format.money')}</dt>
            <dd className="tabular-nums">
              {format.money('1234567.5', 'USD')} · {format.money('98765.4321', 'EUR')}
            </dd>
            <dt className="text-muted-foreground">{t('home.format.date')}</dt>
            <dd>{format.date('2026-12-31', { dateStyle: 'full' })}</dd>
            <dt className="text-muted-foreground">{t('home.format.instant')}</dt>
            <dd>
              {format.dateTime(sampleInstant, { dateStyle: 'medium', timeStyle: 'long' })}
              <span className="block text-xs text-muted-foreground">{t('home.format.instantNote', { instant: sampleInstant })}</span>
            </dd>
          </dl>
        </Card>
      </div>
    </>
  );
}
