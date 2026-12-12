import { Navigate, Outlet, useNavigate } from '@tanstack/react-router';
import { useTranslation } from 'react-i18next';
import { AccessDenied } from './AccessDenied';
import { CommandPalette } from './CommandPalette';
import { Header } from './Header';
import { OfflineBanner } from './OfflineBanner';
import { ShortcutsHelp } from './ShortcutsHelp';
import { Sidebar } from './Sidebar';
import { shell, shellStore } from './ui-state';
import { isAccessDenied, useMe } from '@/shared/auth/me';
import { useApplyProfile } from '@/shared/auth/profile';
import { useStore } from '@/shared/lib/createStore';
import { useShortcut } from '@/shared/shortcuts/context';

/** Carcasa de la aplicación autenticada: menú lateral, cabecera, contenido y diálogos globales. */
export function AppLayout() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const { paletteOpen, helpOpen, sidebarOpen, sidebarCollapsed } = useStore(shellStore);

  const me = useMe();
  useApplyProfile();

  useShortcut('palette.open', () => (shellStore.get().paletteOpen ? shell.setPalette(false) : shell.openPalette()));
  useShortcut('help.open', shell.openHelp);
  useShortcut('sidebar.toggle', shell.toggleSidebar);
  useShortcut('nav.home', () => void navigate({ to: '/' }));
  useShortcut('nav.products', () => void navigate({ to: '/catalog/products' }));
  useShortcut('nav.settings', () => void navigate({ to: '/settings' }));

  // Una cuenta sin tenant solo puede ser de un operador de la plataforma; si no lo es, la consola tampoco lo deja entrar.
  if (isAccessDenied(me.error) && me.error.code === 'tenant.missing') return <Navigate to="/platform" replace />;
  if (isAccessDenied(me.error)) return <AccessDenied error={me.error} onRetry={() => void me.refetch()} />;

  return (
    <div className="flex h-dvh flex-col">
      <a
        href="#main"
        className="sr-only z-50 rounded-md bg-primary px-3 py-2 text-primary-foreground focus:not-sr-only focus:fixed focus:top-2 focus:left-2"
      >
        {t('nav.skipToContent')}
      </a>
      <OfflineBanner />
      <div className="flex min-h-0 flex-1">
        <Sidebar open={sidebarOpen} collapsed={sidebarCollapsed} />
        <div className="flex min-w-0 flex-1 flex-col">
          <Header sidebarExpanded={sidebarOpen || !sidebarCollapsed} />
          <main id="main" tabIndex={-1} className="relative flex-1 overflow-y-auto p-4 outline-none sm:p-6 lg:p-8">
            <Outlet />
          </main>
        </div>
      </div>
      <CommandPalette open={paletteOpen} />
      <ShortcutsHelp open={helpOpen} />
    </div>
  );
}
