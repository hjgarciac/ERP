import { useTranslation } from 'react-i18next';
import { mySessions } from '@/features/identity/api';
import { SessionList } from '@/features/identity/SessionList';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { PageHeader } from '@/shared/ui/misc';

export function SessionsPage() {
  const { t } = useTranslation('identity');
  usePageTitle(t('sessions.mine'));
  return (
    <>
      <PageHeader title={t('sessions.mine')} description={t('sessions.mineDescription')} />
      <SessionList source={mySessions} canRevoke revokeAllLabel={t('sessions.revokeOthers')} />
    </>
  );
}
