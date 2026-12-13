import { createQueryClient } from '@/shared/api/queryClient';
import { isAccessDenied, meQueryKey } from '@/shared/auth/me';
import { menuKey } from '@/shared/layout/menu';
import { userManager } from '@/shared/auth/userManager';

/** La pantalla creía tener un derecho que ya no tiene: cambió el plan, el rol o un interruptor. */
const accessChangedCodes: readonly string[] = [
  'auth.permission_denied',
  'auth.plan_feature_disabled',
  'platform.module_not_licensed',
  'platform.function_unavailable',
];

export const queryClient = createQueryClient({
  // 401 aun tras renovar: se descarta la sesión local; el guard de rutas lleva a /login con returnTo.
  onUnauthorized: () => void userManager.removeUser(),
  // Le cambiaron el acceso a mitad de sesión: se vuelven a pedir la identidad y el menú. Si ya no puede entrar a nada, la
  // carcasa muestra "sin acceso" en vez de la pantalla.
  onForbidden: (error) => {
    if (queryClient.getQueryState(meQueryKey)?.status !== 'success') return;
    if (accessChangedCodes.includes(error.code) || isAccessDenied(error)) {
      void queryClient.invalidateQueries({ queryKey: meQueryKey, exact: true });
      void queryClient.invalidateQueries({ queryKey: menuKey });
    }
  },
});
