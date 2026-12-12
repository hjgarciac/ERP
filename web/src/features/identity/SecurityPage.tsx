import { useTranslation } from 'react-i18next';
import { permissions, useSecurityPolicy, useUpdateSecurityPolicy } from './api';
import { usePermissions } from '@/shared/auth/me';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { ErrorState } from '@/shared/ui/ErrorState';
import { CheckboxField } from '@/shared/ui/field';
import { Card, PageHeader, Spinner } from '@/shared/ui/misc';
import { toast } from '@/shared/ui/toast-store';

export function SecurityPage() {
  const { t } = useTranslation('identity');
  const can = usePermissions();
  const policy = useSecurityPolicy();
  const update = useUpdateSecurityPolicy();
  usePageTitle(t('security.title'));

  return (
    <>
      <PageHeader title={t('security.title')} description={t('security.description')} />
      <Card className="max-w-2xl">
        {policy.isPending ? (
          <Spinner label={t('common:table.loading')} />
        ) : policy.isError && !policy.data ? (
          <ErrorState error={policy.error} onRetry={() => void policy.refetch()} />
        ) : (
          <CheckboxField
            label={t('security.mfaRequired')}
            help={t('security.mfaHelp')}
            // Mientras se guarda muestra lo elegido; si falla, vuelve a lo que tiene el servidor.
            checked={update.isPending ? update.variables.mfaRequired : policy.data.mfaRequired}
            disabled={update.isPending || !can(permissions.policyManage)}
            onChange={(mfaRequired) =>
              update.mutate({ mfaRequired }, { onSuccess: () => toast({ variant: 'success', title: t('security.saved') }) })
            }
          />
        )}
      </Card>
    </>
  );
}
