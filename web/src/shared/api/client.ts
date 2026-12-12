import createClient from 'openapi-fetch';
import type { paths } from './schema.gen';
import { ApiError, toApiError } from './problem';
import { getAccessToken, renewAccessToken } from '@/shared/auth/userManager';
import { env } from '@/shared/config/env';
import i18n from '@/shared/i18n';

/**
 * fetch con autenticación: añade el Bearer token y Accept-Language; ante un 401 intenta una renovación silenciosa
 * y repite la petición una vez. El tenant viaja en el token: el cliente nunca lo envía en el body.
 */
export async function authFetch(input: Request): Promise<Response> {
  const retry = input.clone();
  const send = async (request: Request, token: string | null): Promise<Response> => {
    if (token) request.headers.set('Authorization', `Bearer ${token}`);
    request.headers.set('Accept-Language', i18n.language);
    try {
      return await fetch(request);
    } catch (cause) {
      throw ApiError.network(cause);
    }
  };

  const response = await send(input, await getAccessToken());
  if (response.status !== 401) return response;
  const renewed = await renewAccessToken();
  return renewed ? send(retry, renewed) : response;
}

/** Cliente tipado generado desde el OpenAPI de Erp.Api (npm run gen:api). */
// Sin VITE_API_BASE_URL: mismo origen que la SPA.
export const api = createClient<paths>({ baseUrl: env.apiBaseUrl || window.location.origin, fetch: authFetch });

/**
 * Devuelve `data` o lanza ApiError a partir del ProblemDetails. Uso:
 * `const me = await unwrap(api.GET('/api/v1/me', { signal }))`.
 */
export async function unwrap<T>(
  promise: Promise<{ data?: T; error?: unknown; response: Response }>,
): Promise<T> {
  let result: { data?: T; error?: unknown; response: Response };
  try {
    result = await promise;
  } catch (cause) {
    if (cause instanceof ApiError) throw cause;
    if (cause instanceof DOMException && cause.name === 'AbortError') throw cause;
    throw ApiError.network(cause);
  }
  const { data, error, response } = result;
  if (!response.ok || error !== undefined) throw toApiError(response.status, error);
  return data as T;
}

/** Cabecera Idempotency-Key para escrituras (POST/PUT/PATCH/DELETE). Ver useIdempotentMutation. */
export function idempotencyHeaders(key: string): { 'Idempotency-Key': string } {
  return { 'Idempotency-Key': key };
}
