/**
 * Idiomas disponibles. Para añadir uno: crear locales/<código>/*.json con las mismas claves que es-CO y agregarlo
 * aquí. El código es una etiqueta BCP 47 completa (idioma-REGIÓN): define también el formato de números y fechas.
 */
export const supportedLanguages = [
  { code: 'es-CO', nativeName: 'Español (Colombia)' },
  { code: 'en-US', nativeName: 'English (United States)' },
] as const;

export type LanguageCode = (typeof supportedLanguages)[number]['code'];

export const defaultLanguage: LanguageCode = 'es-CO';

export const namespaces = ['common', 'errors', 'catalog', 'inventory', 'identity', 'access', 'platform', 'rules', 'currencies', 'organization', 'parties', 'transfer', 'sales', 'purchasing', 'receivables', 'fiscal', 'reports'] as const;
export type Namespace = (typeof namespaces)[number];

export function isSupportedLanguage(value: unknown): value is LanguageCode {
  return supportedLanguages.some((l) => l.code === value);
}

/** Idioma soportado más cercano a una lista de preferencias (p. ej. navigator.languages). */
export function matchLanguage(preferred: readonly string[]): LanguageCode {
  for (const tag of preferred) {
    const exact = supportedLanguages.find((l) => l.code.toLowerCase() === tag.toLowerCase());
    if (exact) return exact.code;
    const base = tag.split('-')[0]?.toLowerCase();
    const sameBase = supportedLanguages.find((l) => l.code.split('-')[0]?.toLowerCase() === base);
    if (sameBase) return sameBase.code;
  }
  return defaultLanguage;
}
