import i18n, { type BackendModule, type ReadCallback } from 'i18next';
import { initReactI18next } from 'react-i18next';
import { defaultLanguage, isSupportedLanguage, matchLanguage, namespaces, type LanguageCode } from './languages';
import { storage } from '@/shared/lib/storage';

const LANGUAGE_KEY = 'erp.language';

// Un chunk por idioma y namespace: solo se descarga el idioma en uso.
const bundles = import.meta.glob<{ default: Record<string, unknown> }>('./locales/*/*.json');

const lazyBackend: BackendModule = {
  type: 'backend',
  init: () => undefined,
  read(language: string, namespace: string, callback: ReadCallback) {
    const load = bundles[`./locales/${language}/${namespace}.json`];
    if (!load) {
      callback(null, {});
      return;
    }
    load().then(
      (module) => callback(null, module.default),
      (error: unknown) => callback(error instanceof Error ? error : new Error(String(error)), null),
    );
  },
};

export function detectLanguage(): LanguageCode {
  const saved = storage.get(LANGUAGE_KEY);
  if (isSupportedLanguage(saved)) return saved;
  return typeof navigator === 'undefined' ? defaultLanguage : matchLanguage(navigator.languages);
}

export async function initI18n(language: LanguageCode = detectLanguage()): Promise<typeof i18n> {
  if (!i18n.isInitialized) {
    await i18n
      .use(lazyBackend)
      .use(initReactI18next)
      .init({
        lng: language,
        fallbackLng: defaultLanguage,
        supportedLngs: availableLanguages(),
        load: 'currentOnly',
        ns: [...namespaces],
        defaultNS: 'common',
        interpolation: { escapeValue: false }, // React ya escapa.
        returnNull: false,
        react: { useSuspense: false },
      });
  }
  syncDocumentLanguage(i18n.language);
  return i18n;
}

function availableLanguages(): string[] {
  return Object.keys(bundles)
    .map((path) => path.split('/')[2] ?? '')
    .filter((code, index, all) => code && all.indexOf(code) === index);
}

function syncDocumentLanguage(language: string): void {
  if (typeof document !== 'undefined') document.documentElement.lang = language;
}

export async function changeLanguage(language: LanguageCode): Promise<void> {
  storage.set(LANGUAGE_KEY, language);
  await i18n.changeLanguage(language);
  syncDocumentLanguage(language);
}

export default i18n;
