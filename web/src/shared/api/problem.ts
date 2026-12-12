/**
 * Errores de la Api como ProblemDetails (RFC 9457). La extensión `code` es el contrato estable y la clave de
 * traducción (errors:<code>); `title`/`detail` son ayudas para quien lee el JSON y no se muestran tal cual.
 */
export interface ProblemDetails {
  type?: string | null;
  title?: string | null;
  status?: number | null;
  detail?: string | null;
  instance?: string | null;
  code?: string | null;
  traceId?: string | null;
  /** Errores de validación por campo (ruta en camelCase, como en el JSON enviado). */
  errors?: Record<string, FieldError[]> | null;
  [extension: string]: unknown;
}

/** Error de un campo: `code` es la clave de traducción (errors:<code>) y `args` los valores del mensaje. */
export interface FieldError {
  code: string;
  messageKey?: string;
  args?: Record<string, unknown> | null;
}

/** Códigos de error propios del cliente (no vienen de la Api). */
export const ClientErrorCodes = {
  network: 'client.network_unavailable',
  unexpected: 'client.unexpected',
  invalidResponse: 'client.invalid_response',
} as const;

export class ApiError extends Error {
  readonly status: number;
  readonly code: string;
  readonly problem: ProblemDetails;

  constructor(status: number, problem: ProblemDetails) {
    const code = problem.code ?? defaultCodeForStatus(status);
    super(problem.title ?? code);
    this.name = 'ApiError';
    this.status = status;
    this.code = code;
    this.problem = problem;
  }

  /** Sin respuesta del servidor (sin conexión, DNS, CORS, servidor caído). */
  get isNetworkError(): boolean {
    return this.status === 0;
  }

  /** Errores en los que reintentar la misma petición puede funcionar. */
  get isTransient(): boolean {
    return this.status === 0 || this.status === 408 || this.status === 429 || this.status >= 502;
  }

  get fieldErrors(): Record<string, FieldError[]> {
    return this.problem.errors ?? {};
  }

  static network(cause?: unknown): ApiError {
    const error = new ApiError(0, { code: ClientErrorCodes.network, title: 'Network error' });
    if (cause !== undefined) (error as { cause?: unknown }).cause = cause;
    return error;
  }
}

/** Código genérico cuando la respuesta no trae `code` (p. ej. un 502 del proxy). */
export function defaultCodeForStatus(status: number): string {
  switch (status) {
    case 0:
      return ClientErrorCodes.network;
    case 400:
      return 'http.bad_request';
    case 401:
      return 'auth.unauthenticated';
    case 403:
      return 'auth.forbidden';
    case 404:
      return 'http.not_found';
    case 409:
      return 'http.conflict';
    case 412:
      return 'http.precondition_failed';
    case 422:
      return 'http.validation_failed';
    case 429:
      return 'http.too_many_requests';
    default:
      return status >= 500 ? 'http.server_error' : ClientErrorCodes.unexpected;
  }
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}

/** Convierte un cuerpo de error cualquiera (problem+json, JSON, texto o nada) en ApiError. */
export function toApiError(status: number, body: unknown): ApiError {
  if (isRecord(body)) {
    const problem: ProblemDetails = { ...body };
    if (typeof body['status'] !== 'number') problem.status = status;
    if (typeof body['code'] !== 'string') problem.code = null;
    return new ApiError(status, problem);
  }
  return new ApiError(status, { status, title: typeof body === 'string' && body ? body.slice(0, 200) : null });
}

/** Clave de traducción para mostrar el error. Ver locales/<lng>/errors.json. */
export function errorMessageKey(error: unknown): { key: string; fallbackKey: string } {
  if (error instanceof ApiError) {
    return { key: `errors:${error.code}`, fallbackKey: `errors:${defaultCodeForStatus(error.status)}` };
  }
  return { key: `errors:${ClientErrorCodes.unexpected}`, fallbackKey: `errors:${ClientErrorCodes.unexpected}` };
}
