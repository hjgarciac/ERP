import { useMutation, type UseMutationOptions, type UseMutationResult } from '@tanstack/react-query';
import { useRef } from 'react';
import { ApiError } from './problem';

export const MAX_IDEMPOTENT_RETRIES = 3;

export type IdempotentMutationOptions<TData, TVariables extends object, TContext = unknown> = Omit<
  UseMutationOptions<TData, ApiError, TVariables, TContext>,
  'mutationFn' | 'retry'
> & {
  /** Recibe la Idempotency-Key, estable entre reintentos de la MISMA llamada a mutate(). */
  mutationFn: (variables: TVariables, idempotencyKey: string) => Promise<TData>;
};

export function shouldRetryIdempotent(failureCount: number, error: unknown): boolean {
  return failureCount < MAX_IDEMPOTENT_RETRIES && error instanceof ApiError && error.isTransient;
}

/**
 * Mutación segura de reintentar: cada llamada a mutate() obtiene una Idempotency-Key (UUID) que se reutiliza en
 * los reintentos automáticos (errores transitorios con backoff) y al reanudar tras volver la conexión (las
 * mutaciones quedan en pausa sin red: networkMode "online"). Así el servidor nunca aplica dos veces la misma
 * escritura. Pasa un objeto de variables nuevo en cada envío.
 */
export function useIdempotentMutation<TData, TVariables extends object, TContext = unknown>(
  options: IdempotentMutationOptions<TData, TVariables, TContext>,
): UseMutationResult<TData, ApiError, TVariables, TContext> {
  const keys = useRef(new WeakMap<TVariables, string>());
  const { mutationFn, meta, ...rest } = options;
  return useMutation<TData, ApiError, TVariables, TContext>({
    ...rest,
    meta: { ...meta, idempotent: true },
    networkMode: 'online',
    retry: shouldRetryIdempotent,
    retryDelay: rest.retryDelay ?? ((attempt) => Math.min(1000 * 2 ** attempt, 15_000)),
    mutationFn: (variables) => {
      let key = keys.current.get(variables);
      if (!key) {
        key = crypto.randomUUID();
        keys.current.set(variables, key);
      }
      return mutationFn(variables, key);
    },
  });
}
