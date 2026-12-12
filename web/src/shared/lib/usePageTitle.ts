import { useEffect } from 'react';
import { useTranslation } from 'react-i18next';

/** Título del documento por pantalla (lo anuncian los lectores de pantalla al navegar). */
export function usePageTitle(title: string): void {
  const { t } = useTranslation();
  useEffect(() => {
    document.title = `${title} · ${t('app.name')}`;
  }, [title, t]);
}
