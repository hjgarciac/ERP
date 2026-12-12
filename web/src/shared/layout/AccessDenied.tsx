import { LogOut } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { signOut } from '@/shared/auth/session';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { Button } from '@/shared/ui/button';
import { ErrorState } from '@/shared/ui/ErrorState';
import { PageHeader } from '@/shared/ui/misc';

/** La sesión es válida pero la Api no deja entrar (usuario bloqueado, tenant inactivo): solo queda salir o reintentar. */
export function AccessDenied({ error, onRetry }: { error: unknown; onRetry: () => void }) {
  const { t } = useTranslation();
  usePageTitle(t('accessDenied.title'));
  return (
    <main className="mx-auto max-w-xl px-4 py-16">
      <PageHeader title={t('accessDenied.title')} description={t('accessDenied.description')} />
      <ErrorState error={error} onRetry={onRetry} />
      <Button className="mt-4" variant="outline" onClick={() => void signOut()}>
        <LogOut aria-hidden />
        {t('auth.signOut')}
      </Button>
    </main>
  );
}
