import { QueryClientProvider } from '@tanstack/react-query';
import { RouterProvider } from '@tanstack/react-router';
import { useEffect } from 'react';
import { AuthProvider, useAuth } from 'react-oidc-context';
import { useTranslation } from 'react-i18next';
import { router } from './router';
import { queryClient } from './queryClient';
import { CALLBACK_PATH, userManager } from '@/shared/auth/userManager';
import { ShortcutsProvider } from '@/shared/shortcuts/ShortcutsProvider';
import { Spinner } from '@/shared/ui/misc';
import { Toaster } from '@/shared/ui/Toaster';


/** Quita code/state de la URL tras el intercambio (no deben quedar en el historial). */
function onSigninCallback(): void {
  window.history.replaceState(window.history.state, document.title, window.location.pathname);
}

function AuthenticatedRouter() {
  const auth = useAuth();
  const { t } = useTranslation();

  // Reevalúa los guards de ruta cuando cambia la sesión (login, logout, expiración).
  useEffect(() => {
    void router.invalidate();
  }, [auth.isAuthenticated]);

  // Si el refresco silencioso falla y el token expira, se cierra la sesión local; al salir, se limpia la caché.
  useEffect(() => {
    const offExpired = auth.events.addAccessTokenExpired(() => void auth.removeUser());
    const offUnloaded = auth.events.addUserUnloaded(() => queryClient.clear());
    return () => {
      offExpired();
      offUnloaded();
    };
  }, [auth]);

  const onCallback = window.location.pathname === CALLBACK_PATH;
  if (auth.isLoading && !onCallback) {
    return (
      <div className="flex min-h-dvh items-center justify-center">
        <Spinner label={t('auth.loading')} />
      </div>
    );
  }
  return <RouterProvider router={router} context={{ auth: { isAuthenticated: auth.isAuthenticated }, queryClient }} />;
}

export function App() {
  return (
    <AuthProvider
      userManager={userManager}
      onSigninCallback={onSigninCallback}
      skipSigninCallback={window.location.pathname !== CALLBACK_PATH}
    >
      <QueryClientProvider client={queryClient}>
        <ShortcutsProvider>
          <AuthenticatedRouter />
          <Toaster />
        </ShortcutsProvider>
      </QueryClientProvider>
    </AuthProvider>
  );
}
