import { getRouteApi } from '@tanstack/react-router';
import { LogIn } from 'lucide-react';
import { useEffect, useState } from 'react';
import { useAuth } from 'react-oidc-context';
import { useTranslation } from 'react-i18next';
import { completeSignOut } from '@/shared/auth/session';
import { safeReturnTo, type SigninState } from '@/shared/auth/userManager';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { Button } from '@/shared/ui/button';
import { Card } from '@/shared/ui/misc';

const route = getRouteApi('/login');

export function LoginPage() {
  const { t, i18n } = useTranslation();
  const auth = useAuth();
  const { returnTo } = route.useSearch();
  const [loggedOut, setLoggedOut] = useState(false);
  useEffect(() => {
    let active = true;
    void completeSignOut().then((signedOut) => active && setLoggedOut(signedOut));
    return () => {
      active = false;
    };
  }, []);
  const [redirecting, setRedirecting] = useState(false);
  usePageTitle(t('auth.signInTitle'));

  const signIn = async () => {
    setRedirecting(true);
    try {
      const state: SigninState = { returnTo: safeReturnTo(returnTo) };
      // ui_locales: Keycloak muestra el formulario en el idioma de la app (es / en).
      await auth.signinRedirect({ state, ui_locales: i18n.language.split('-')[0] });
    } catch {
      setRedirecting(false);
    }
  };

  return (
    <main className="flex min-h-dvh items-center justify-center bg-muted/50 p-4">
      <Card className="w-full max-w-sm space-y-6 p-8 text-center">
        <img src="/favicon.svg" alt="" className="mx-auto size-12" />
        <div className="space-y-2">
          <h1 className="text-2xl font-semibold">{t('auth.signInTitle')}</h1>
          <p className="text-sm text-muted-foreground">{t('auth.signInDescription')}</p>
        </div>
        {loggedOut ? (
          <p role="status" className="rounded-md bg-accent px-3 py-2 text-sm text-accent-foreground">
            {t('auth.signedOut')}
          </p>
        ) : null}
        {auth.error ? (
          <p role="alert" className="rounded-md border border-destructive/60 px-3 py-2 text-sm text-destructive">
            {t('auth.signInError')}
          </p>
        ) : null}
        <Button size="lg" className="w-full" onClick={() => void signIn()} disabled={redirecting}>
          <LogIn aria-hidden />
          {redirecting ? t('auth.redirecting') : t('auth.signIn')}
        </Button>
      </Card>
    </main>
  );
}
