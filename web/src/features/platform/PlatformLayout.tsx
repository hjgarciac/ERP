import { Link, Outlet } from '@tanstack/react-router';
import { LogOut } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { usePlanCatalog } from './api';
import { ApiError } from '@/shared/api/problem';
import { signOut } from '@/shared/auth/session';
import { AccessDenied } from '@/shared/layout/AccessDenied';
import { LanguageMenu, ThemeMenu } from '@/shared/layout/Header';
import { Button } from '@/shared/ui/button';

const links = [
  { to: '/platform', labelKey: 'console.tenants', exact: true },
  { to: '/platform/plans', labelKey: 'console.plans', exact: false },
  { to: '/platform/flags', labelKey: 'console.flags', exact: false },
] as const;

/**
 * Consola de los operadores de la plataforma. Tiene su propia carcasa: un operador no pertenece a ningún tenant, así que
 * no tiene menú, empresa ni perfil. La Api decide quién entra; aquí solo se muestra su respuesta.
 */
export function PlatformLayout() {
  const { t } = useTranslation('platform');
  const catalog = usePlanCatalog();

  if (catalog.error instanceof ApiError && catalog.error.status === 403) {
    return <AccessDenied error={catalog.error} onRetry={() => void catalog.refetch()} />;
  }

  return (
    <div className="flex h-dvh flex-col">
      <a
        href="#main"
        className="sr-only z-50 rounded-md bg-primary px-3 py-2 text-primary-foreground focus:not-sr-only focus:fixed focus:top-2 focus:left-2"
      >
        {t('common:nav.skipToContent')}
      </a>
      <header className="flex min-h-14 flex-wrap items-center gap-x-4 gap-y-1 border-b border-border px-4 py-2">
        <span className="flex items-center gap-2 font-semibold">
          <img src="/favicon.svg" alt="" className="size-7" />
          {t('console.title')}
        </span>
        <nav aria-label={t('console.title')} className="order-last flex w-full gap-1 sm:order-none sm:w-auto sm:flex-1">
          {links.map((link) => (
            <Link
              key={link.to}
              to={link.to}
              className="rounded-md px-3 py-1.5 text-sm hover:bg-accent hover:text-accent-foreground"
              activeProps={{ className: 'bg-accent font-medium text-accent-foreground', 'aria-current': 'page' }}
              activeOptions={{ exact: link.exact }}
            >
              {t(link.labelKey)}
            </Link>
          ))}
        </nav>
        <div className="ml-auto flex items-center gap-1">
          <LanguageMenu />
          <ThemeMenu />
          <Button variant="ghost" size="icon" aria-label={t('common:auth.signOut')} onClick={() => void signOut()}>
            <LogOut aria-hidden />
          </Button>
        </div>
      </header>
      <main id="main" tabIndex={-1} className="relative flex-1 overflow-y-auto p-4 outline-none sm:p-6 lg:p-8">
        <Outlet />
      </main>
    </div>
  );
}
