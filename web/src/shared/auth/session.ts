import { userManager } from './userManager';

interface SignoutState {
  signedOut: true;
}

/**
 * Cierre de sesión en Keycloak (RP-initiated logout). Keycloak vuelve a /login?state=... y ese state (guardado por
 * oidc-client-ts) confirma que la vuelta corresponde a un cierre de sesión iniciado aquí.
 */
export async function signOut(): Promise<void> {
  const user = await userManager.getUser();
  const state: SignoutState = { signedOut: true };
  await userManager.signoutRedirect({ id_token_hint: user?.id_token, state });
}

let pending: Promise<boolean> | null = null;

/**
 * Procesa la vuelta del logout de Keycloak si la URL trae `state`. Devuelve true si se acaba de cerrar sesión.
 * Idempotente (StrictMode monta dos veces): el state solo se puede consumir una vez.
 */
export function completeSignOut(): Promise<boolean> {
  if (!new URLSearchParams(window.location.search).has('state')) return Promise.resolve(false);
  pending ??= userManager
    .signoutRedirectCallback()
    .then((response) => (response.userState as SignoutState | undefined)?.signedOut === true)
    .catch(() => false)
    .finally(() => {
      // Limpia el state de la URL (no debe quedar en el historial).
      window.history.replaceState(window.history.state, document.title, window.location.pathname);
    });
  return pending;
}
