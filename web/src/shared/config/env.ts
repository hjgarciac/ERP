/** Configuración de ejecución leída de variables VITE_* (ver web/.env.example). */
function read(name: string, fallback: string): string {
  const value = (import.meta.env as Record<string, string | undefined>)[name];
  return value === undefined || value === '' ? fallback : value;
}

function browserTimeZone(): string {
  return Intl.DateTimeFormat().resolvedOptions().timeZone;
}

export const env = {
  oidcAuthority: read('VITE_OIDC_AUTHORITY', 'http://localhost:8080/realms/erp'),
  oidcClientId: read('VITE_OIDC_CLIENT_ID', 'erp-web'),
  /** Vacío = mismo origen (proxy de Vite en desarrollo, proxy inverso en producción). */
  apiBaseUrl: read('VITE_API_BASE_URL', ''),
  defaultTimeZone: read('VITE_DEFAULT_TIME_ZONE', browserTimeZone()),
} as const;
