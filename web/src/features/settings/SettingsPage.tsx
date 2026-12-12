import { Link } from '@tanstack/react-router';
import { useTranslation } from 'react-i18next';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { setTheme, useTheme, type ThemePreference } from '@/shared/theme/theme';
import { Field } from '@/shared/ui/field';
import { NativeSelect } from '@/shared/ui/input';
import { Card, PageHeader } from '@/shared/ui/misc';

/** Preferencias de este navegador. Idioma y zona horaria son del usuario: están en su perfil. */
export function SettingsPage() {
  const { t } = useTranslation();
  const theme = useTheme();
  usePageTitle(t('settings.title'));

  return (
    <>
      <PageHeader title={t('settings.title')} description={t('settings.description')} />
      <Card className="max-w-2xl space-y-5">
        <Field label={t('theme.label')}>
          {(c) => (
            <NativeSelect {...c} value={theme} onChange={(e) => setTheme(e.target.value as ThemePreference)}>
              {(['light', 'dark', 'system'] as const).map((v) => (
                <option key={v} value={v}>
                  {t(`theme.${v}`)}
                </option>
              ))}
            </NativeSelect>
          )}
        </Field>
        <Link to="/account/profile" className="inline-block text-sm text-primary hover:underline">
          {t('settings.profileLink')}
        </Link>
      </Card>
    </>
  );
}
