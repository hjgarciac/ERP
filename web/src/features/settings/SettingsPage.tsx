import { useId, useMemo } from 'react';
import { useTranslation } from 'react-i18next';
import { changeLanguage } from '@/shared/i18n';
import { isSupportedLanguage, supportedLanguages } from '@/shared/i18n/languages';
import { setRegionalSettings, useRegionalSettings } from '@/shared/i18n/regional';
import { useFormat } from '@/shared/i18n/useFormat';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { setTheme, useTheme, type ThemePreference } from '@/shared/theme/theme';
import { Label, NativeSelect } from '@/shared/ui/input';
import { Card, PageHeader } from '@/shared/ui/misc';

export function SettingsPage() {
  const { t, i18n } = useTranslation();
  const id = useId();
  const regional = useRegionalSettings();
  const theme = useTheme();
  const format = useFormat();
  usePageTitle(t('settings.title'));

  const timeZones = useMemo(() => {
    const all = Intl.supportedValuesOf('timeZone');
    return all.includes(regional.timeZone) ? all : [regional.timeZone, ...all];
  }, [regional.timeZone]);

  return (
    <>
      <PageHeader title={t('settings.title')} description={t('settings.description')} />
      <Card className="max-w-2xl space-y-5">
        <div className="space-y-1.5">
          <Label htmlFor={`${id}-lang`}>{t('language.label')}</Label>
          <NativeSelect
            id={`${id}-lang`}
            value={i18n.language}
            onChange={(e) => {
              if (isSupportedLanguage(e.target.value)) void changeLanguage(e.target.value);
            }}
          >
            {supportedLanguages.map((l) => (
              <option key={l.code} value={l.code} lang={l.code}>
                {l.nativeName}
              </option>
            ))}
          </NativeSelect>
        </div>
        <div className="space-y-1.5">
          <Label htmlFor={`${id}-tz`}>{t('settings.timeZone')}</Label>
          <NativeSelect
            id={`${id}-tz`}
            value={regional.timeZone}
            aria-describedby={`${id}-tz-help`}
            onChange={(e) => setRegionalSettings({ timeZone: e.target.value })}
          >
            {timeZones.map((tz) => (
              <option key={tz} value={tz}>
                {tz}
              </option>
            ))}
          </NativeSelect>
          <p id={`${id}-tz-help`} className="text-xs text-muted-foreground">
            {t('settings.timeZoneHelp', { now: format.dateTime(new Date(), { dateStyle: 'medium', timeStyle: 'short' }) })}
          </p>
        </div>
        <div className="space-y-1.5">
          <Label htmlFor={`${id}-theme`}>{t('theme.label')}</Label>
          <NativeSelect id={`${id}-theme`} value={theme} onChange={(e) => setTheme(e.target.value as ThemePreference)}>
            {(['light', 'dark', 'system'] as const).map((v) => (
              <option key={v} value={v}>
                {t(`theme.${v}`)}
              </option>
            ))}
          </NativeSelect>
        </div>
      </Card>
    </>
  );
}
