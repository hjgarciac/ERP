import { useTranslation } from 'react-i18next';
import { useOwnUsage } from './api';
import { UsageTable } from './UsageTable';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { ErrorState } from '@/shared/ui/ErrorState';
import { Card, PageHeader, Spinner } from '@/shared/ui/misc';

/** Plan y consumo del propio tenant. */
export function UsagePage() {
  const { t } = useTranslation('platform');
  const usage = useOwnUsage();
  usePageTitle(t('usage.pageTitle'));
  return (
    <>
      <PageHeader title={t('usage.pageTitle')} description={t('usage.description')} />
      <Card>
        {usage.data ? (
          <>
            {usage.data.planCode ? (
              <p className="mb-3 text-sm">
                {t('tenants.plan')}: <strong>{t(`plans.names.${usage.data.planCode}`, { defaultValue: usage.data.planCode })}</strong>
              </p>
            ) : null}
            <UsageTable usage={usage.data} />
          </>
        ) : usage.isError ? (
          <ErrorState error={usage.error} onRetry={() => void usage.refetch()} />
        ) : (
          <Spinner label={t('common:table.loading')} />
        )}
      </Card>
    </>
  );
}
