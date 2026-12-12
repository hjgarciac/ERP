import { useCallback } from 'react';
import { useTranslation } from 'react-i18next';

/** Los roles predefinidos se llaman según el idioma de quien mira; los demás, como los nombró el tenant. */
export function useRoleName() {
  const { t } = useTranslation('access');
  return useCallback(
    (templateKey: string | null, name: string): string => (templateKey ? t(`predefined.${templateKey}.name`, { defaultValue: name }) : name),
    [t],
  );
}
