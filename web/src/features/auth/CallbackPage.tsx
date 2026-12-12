import { Link, useNavigate } from '@tanstack/react-router';
import { useEffect } from 'react';
import { useAuth } from 'react-oidc-context';
import { useTranslation } from 'react-i18next';
import { returnToFromUser } from '@/shared/auth/userManager';
import { Button } from '@/shared/ui/button';
import { Spinner } from '@/shared/ui/misc';

/**
 * Destino del redirect de Keycloak. AuthProvider intercambia el código (PKCE); cuando la sesión queda lista se
 * vuelve a la ruta original guardada en el state de OIDC (solo rutas del mismo origen).
 */
export function CallbackPage() {
  const { t } = useTranslation();
  const auth = useAuth();
  const navigate = useNavigate();

  useEffect(() => {
    if (auth.isAuthenticated) void navigate({ href: returnToFromUser(auth.user ?? undefined), replace: true });
  }, [auth.isAuthenticated, auth.user, navigate]);

  return (
    <main className="flex min-h-dvh items-center justify-center p-4">
      {auth.error ? (
        <div role="alert" className="space-y-4 text-center">
          <p className="font-medium">{t('auth.signInError')}</p>
          <Button asChild variant="outline">
            <Link to="/login" search={{}}>
              {t('auth.backToLogin')}
            </Link>
          </Button>
        </div>
      ) : (
        <Spinner label={t('auth.completing')} />
      )}
    </main>
  );
}
