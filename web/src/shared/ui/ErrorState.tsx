import { CircleAlert, RotateCw } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { Button } from './button';
import { ApiError } from '@/shared/api/problem';
import { translateError } from '@/shared/api/queryClient';

/** Error en línea (pantalla o sección) a partir de un ProblemDetails, con reintento opcional. */
export function ErrorState({ error, onRetry, className }: { error: unknown; onRetry?: () => void; className?: string }) {
  const { t } = useTranslation();
  const traceId = error instanceof ApiError && typeof error.problem.traceId === 'string' ? error.problem.traceId : null;
  const code = error instanceof ApiError ? error.code : null;
  return (
    <div role="alert" className={className}>
      <div className="flex items-start gap-3 rounded-lg border border-destructive/60 bg-destructive/5 p-4">
        <CircleAlert className="mt-0.5 size-5 shrink-0 text-destructive" aria-hidden />
        <div className="flex-1 space-y-1">
          <p className="text-sm font-medium">{translateError(error)}</p>
          {code || traceId ? (
            <p className="text-xs text-muted-foreground">
              {code ? t('errors:code', { code }) : null}
              {traceId ? ` · ${t('errors:trace', { traceId })}` : null}
            </p>
          ) : null}
        </div>
        {onRetry ? (
          <Button variant="outline" size="sm" onClick={onRetry}>
            <RotateCw aria-hidden />
            {t('actions.retry')}
          </Button>
        ) : null}
      </div>
    </div>
  );
}
