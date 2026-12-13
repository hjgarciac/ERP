import { Navigate, Outlet, useNavigate, useRouterState } from '@tanstack/react-router';
import { useEffect, useRef } from 'react';
import { useTranslation } from 'react-i18next';
import { AccessDenied } from './AccessDenied';
import { CommandPalette } from './CommandPalette';
import { Header } from './Header';
import { pageAt, useMenu, useMenuShortcuts, useRecordOpened } from './menu';
import { OfflineBanner } from './OfflineBanner';
import { ShortcutsHelp } from './ShortcutsHelp';
import { Sidebar } from './Sidebar';
import { shell, shellStore } from './ui-state';
import { catalogProductsRead } from '@/shared/auth/access';
import { isAccessDenied, useMe, usePermissions } from '@/shared/auth/me';
import { useApplyProfile } from '@/shared/auth/profile';
import { useStore } from '@/shared/lib/createStore';
import { useShortcut } from '@/shared/shortcuts/context';

/** Anota en «recientes» cada pantalla del menú que se abre. Inicio no: ya está siempre a mano. */
function useRecordRecents(): void {
  const items = useMenu().data;
  const { recents, isReady } = useMenuShortcuts();
  const { mutate } = useRecordOpened();
  const pathname = useRouterState({ select: (state) => state.resolvedLocation?.pathname ?? state.location.pathname });
  const page = pageAt(items ?? [], pathname);
  const code = page && page.route !== '/' ? page.code : undefined;
  const latest = recents[0]?.code;
  const opened = useRef<string | undefined>(undefined);
  useEffect(() => {
    // Una vez por pantalla abierta, aunque guardarlo falle o la lista cambie desde otra pestaña.
    if (!isReady || opened.current === code) return;
    opened.current = code;
    if (code !== undefined && latest !== code) mutate({ code });
  }, [code, latest, isReady, mutate]);
}

/** Carcasa de la aplicación autenticada: menú lateral, cabecera, contenido y diálogos globales. */
export function AppLayout() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const { paletteOpen, helpOpen, sidebarOpen, sidebarCollapsed } = useStore(shellStore);

  const me = useMe();
  useApplyProfile();
  useRecordRecents();
  const can = usePermissions();

  useShortcut('palette.open', () => (shellStore.get().paletteOpen ? shell.setPalette(false) : shell.openPalette()));
  useShortcut('help.open', shell.openHelp);
  useShortcut('sidebar.toggle', shell.toggleSidebar);
  useShortcut('nav.home', () => void navigate({ to: '/' }));
  useShortcut('nav.products', () => void navigate({ to: '/catalog/products' }), can(catalogProductsRead));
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
