import { UserManager, WebStorageStateStore, type SigninSilentArgs, type User } from 'oidc-client-ts';
import { env } from '@/shared/config/env';

export const CALLBACK_PATH = '/auth/callback';
export const LOGIN_PATH = '/login';

/**
 * Keycloak rota el refresh token y rechaza uno ya usado (se trataría como robado): si varias peticiones reciben 401 a la
 * vez, o coinciden con la renovación automática, todas esperan la misma renovación.
 */
class SingleRenewalUserManager extends UserManager {
  private renewal: Promise<User | null> | null = null;

  override signinSilent(args?: SigninSilentArgs): Promise<User | null> {
    this.renewal ??= super.signinSilent(args).finally(() => {
      this.renewal = null;
    });
    return this.renewal;
  }
}

/**
 * Cliente OIDC: Authorization Code + PKCE (S256) contra el cliente público erp-web de Keycloak.
 * - Refresco silencioso con refresh token (automaticSilentRenew) antes de que expire el access token.
 * - Sesión en sessionStorage: se pierde al cerrar la pestaña y no la comparten otras pestañas ni otros orígenes.
 */
export const userManager = new SingleRenewalUserManager({
  authority: env.oidcAuthority,
  client_id: env.oidcClientId,
  redirect_uri: `${window.location.origin}${CALLBACK_PATH}`,
  post_logout_redirect_uri: `${window.location.origin}${LOGIN_PATH}`,
  response_type: 'code',
  scope: 'openid profile email',
  automaticSilentRenew: true,
  // Sin iframe de sesión: Keycloak 26 bloquea cookies de terceros en él; la renovación usa refresh token.
  monitorSession: false,
  userStore: new WebStorageStateStore({ store: window.sessionStorage }),
  // El token se renueva 60 s antes de expirar (accessTokenLifespan del realm: 300 s).
  accessTokenExpiringNotificationTimeInSeconds: 60,
});

/** Estado que viaja en el parámetro state de OIDC: a dónde volver tras iniciar sesión. */
export interface SigninState {
  returnTo?: string;
}

/**
 * Solo rutas relativas del mismo origen: evita redirecciones abiertas ("//evil.example", "https://...", "javascript:").
 */
export function safeReturnTo(value: unknown): string {
  if (typeof value !== 'string' || !value.startsWith('/') || value.startsWith('//') || value.startsWith('/\\')) {
    return '/';
  }
  if (value.startsWith(CALLBACK_PATH) || value.startsWith(LOGIN_PATH)) return '/';
  return value;
}

export function returnToFromUser(user: User | undefined): string {
  return safeReturnTo((user?.state as SigninState | undefined)?.returnTo);
}

/** Access token vigente o null; lo usa el cliente HTTP. */
export async function getAccessToken(): Promise<string | null> {
  const user = await userManager.getUser();
  return user && !user.expired ? user.access_token : null;
}

/** Intenta renovar la sesión sin interacción; devuelve el nuevo token o null si hay que iniciar sesión otra vez. */
export async function renewAccessToken(): Promise<string | null> {
  try {
    const user = await userManager.signinSilent();
    return user?.access_token ?? null;
  } catch {
    return null;
  }
}
