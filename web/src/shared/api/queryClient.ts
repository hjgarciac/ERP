import { MutationCache, QueryCache, QueryClient } from '@tanstack/react-query';
import { ApiError, errorMessageKey } from './problem';
import i18n from '@/shared/i18n';
import { formatNumber } from '@/shared/i18n/format';
import { toast } from '@/shared/ui/toast-store';

declare module '@tanstack/react-query' {
  interface Register {
    defaultError: ApiError;
    queryMeta: { suppressErrorToast?: boolean };
    mutationMeta: { suppressErrorToast?: boolean; idempotent?: boolean };
  }
}

export interface QueryClientHooks {
  /** La Api respondió 401 aun tras intentar renovar el token: hay que volver a iniciar sesión. */
  onUnauthorized: () => void;
  /** La Api negó la petición (403): puede ser un permiso o que el usuario perdió todo el acceso. */
  onForbidden?: (error: ApiError) => void;
}

/**
 * Los valores del mensaje con el formato del idioma: la Api manda 12.6 y en es-CO se lee 12,6. Solo los números con decimales;
 * los enteros (líneas, años, cantidades exactas) se dejan como llegan. Si el error trae `currency`, sus números son montos en esa
 * moneda y todos llevan separador de miles: «20.000 COP», no «20000 COP».
 */
export function localizeArgs(args: Record<string, unknown> | null | undefined): Record<string, unknown> {
  if (!args) return {};
  const amounts = typeof args['currency'] === 'string';
  return Object.fromEntries(
    Object.entries(args).map(([name, value]) => [
      name,
      typeof value === 'number' && (amounts || !Number.isInteger(value))
        ? formatNumber(i18n.language, value, { maximumFractionDigits: 10 })
        : value,
    ]),
  );
}

/** Mensaje traducido para un error cualquiera (ProblemDetails `code` → errors:<code>, con respaldo por status). */
export function translateError(error: unknown): string {
  const { key, fallbackKey } = errorMessageKey(error);
  const args = error instanceof ApiError ? (error.problem['args'] as Record<string, unknown> | null | undefined) : null;
  return i18n.t(key, { ...localizeArgs(args), defaultValue: i18n.t(fallbackKey) });
}

/** Primer error de validación del campo, traducido; undefined si el campo no tiene. */
export function fieldErrorMessage(error: unknown, field: string): string | undefined {
  const first = error instanceof ApiError ? error.fieldErrors[field]?.[0] : undefined;
  return first && i18n.t(`errors:${first.code}`, { ...localizeArgs(first.args), defaultValue: i18n.t('errors:validation.invalid') });
}

export function notifyError(error: unknown): void {
  const code = error instanceof ApiError ? error.code : 'unknown';
  const traceId = error instanceof ApiError && typeof error.problem.traceId === 'string' ? error.problem.traceId : null;
  toast({
    id: `error:${code}`,
    variant: 'error',
    title: translateError(error),
    ...(traceId ? { description: i18n.t('errors:trace', { traceId }) } : {}),
  });
}

/**
 * Política global:
 * - Consultas: reintento solo en errores transitorios; el error se muestra en la propia pantalla, y como toast solo
 *   si ya había datos (falla un refresco en segundo plano).
 * - Mutaciones: sin reintento por defecto (useIdempotentMutation lo activa); error siempre como toast salvo
 *   meta.suppressErrorToast (formularios que lo muestran en el campo).
 * - 401: el cliente HTTP ya intentó renovar el token; se manda a iniciar sesión.
 * - Sin conexión (networkMode "online"): consultas y mutaciones quedan en pausa y se reanudan al reconectar.
 */
export function createQueryClient(hooks: QueryClientHooks): QueryClient {
  const handle = (error: ApiError, showToast: boolean) => {
    if (error instanceof ApiError && error.status === 401) {
      hooks.onUnauthorized();
      return;
    }
    if (error instanceof ApiError && error.status === 403) hooks.onForbidden?.(error);
    if (showToast) notifyError(error);
  };

  return new QueryClient({
    queryCache: new QueryCache({
      onError: (error, query) => handle(error, !query.meta?.suppressErrorToast && query.state.data !== undefined),
    }),
    mutationCache: new MutationCache({
      onError: (error, _variables, _context, mutation) => handle(error, !mutation.meta?.suppressErrorToast),
    }),
    defaultOptions: {
      queries: {
        staleTime: 30_000,
        networkMode: 'online',
        retry: (failureCount, error) => failureCount < 2 && error instanceof ApiError && error.isTransient,
      },
      mutations: { networkMode: 'online', retry: false },
    },
  });
}
