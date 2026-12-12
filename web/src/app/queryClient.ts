import { createQueryClient } from '@/shared/api/queryClient';
import { userManager } from '@/shared/auth/userManager';

export const queryClient = createQueryClient({
  // 401 aun tras renovar: se descarta la sesión local; el guard de rutas lleva a /login con returnTo.
  onUnauthorized: () => void userManager.removeUser(),
});
