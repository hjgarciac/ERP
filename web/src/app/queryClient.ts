import { createQueryClient } from '@/shared/api/queryClient';
import { isAccessDenied, meQueryKey } from '@/shared/auth/me';
import { userManager } from '@/shared/auth/userManager';

export const queryClient = createQueryClient({
  // 401 aun tras renovar: se descarta la sesión local; el guard de rutas lleva a /login con returnTo.
  onUnauthorized: () => void userManager.removeUser(),
  // Bloqueado a mitad de sesión: se vuelve a pedir la identidad y la carcasa muestra "sin acceso" en vez de la pantalla.
  onForbidden: (error) => {
    if (isAccessDenied(error) && queryClient.getQueryState(meQueryKey)?.status === 'success') {
      void queryClient.invalidateQueries({ queryKey: meQueryKey, exact: true });
    }
  },
});
