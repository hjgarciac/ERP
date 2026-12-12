import { useQueryClient } from '@tanstack/react-query';
import { WifiOff } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { useOnline, usePausedMutationCount } from '@/shared/offline/useOnline';
import { Button } from '@/shared/ui/button';

/** Aviso de "sin conexión": las consultas y mutaciones quedan en pausa y se reanudan solas al reconectar. */
export function OfflineBanner() {
  const { t } = useTranslation();
  const online = useOnline();
  const pending = usePausedMutationCount();
  const queryClient = useQueryClient();

  return (
    <div role="status" aria-live="polite">
      {online ? null : (
        <div className="flex flex-wrap items-center justify-center gap-3 bg-warning px-4 py-2 text-sm text-warning-foreground">
          <WifiOff className="size-4" aria-hidden />
          <span className="font-medium">{t('offline.title')}</span>
          <span>{pending > 0 ? t('offline.pending', { count: pending }) : t('offline.description')}</span>
          <Button
            variant="outline"
            size="sm"
            className="h-7 border-warning-foreground/40 bg-transparent"
            onClick={() => {
              // Comprueba la red ya: si hay conexión, reanuda las mutaciones idempotentes en pausa y refresca.
              if (navigator.onLine) {
                void queryClient.resumePausedMutations();
                void queryClient.refetchQueries({ type: 'active' });
              }
            }}
          >
            {t('actions.retry')}
          </Button>
        </div>
      )}
    </div>
  );
}
