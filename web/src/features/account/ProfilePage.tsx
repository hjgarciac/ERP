import { Link } from '@tanstack/react-router';
import { useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { fieldErrorMessage } from '@/shared/api/queryClient';
import { useMe, type CurrentIdentity } from '@/shared/auth/me';
import { useUpdateProfile } from '@/shared/auth/profile';
import { matchLanguage } from '@/shared/i18n/languages';
import { useFormat } from '@/shared/i18n/useFormat';
import { formatDateTime } from '@/shared/i18n/format';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { Button } from '@/shared/ui/button';
import { ErrorState } from '@/shared/ui/ErrorState';
import { Field } from '@/shared/ui/field';
import { Card, PageHeader, Spinner } from '@/shared/ui/misc';
import { LanguageSelect, TimeZoneSelect } from '@/shared/ui/regional-selects';
import { toast } from '@/shared/ui/toast-store';

export function ProfilePage() {
  const { t } = useTranslation('identity');
  const me = useMe();
  usePageTitle(t('profile.title'));
  return (
    <>
      <PageHeader title={t('profile.title')} description={t('profile.description')} />
      <Card className="max-w-2xl">
        {me.isPending ? (
          <Spinner label={t('common:table.loading')} />
        ) : me.isError && !me.data ? (
          <ErrorState error={me.error} onRetry={() => void me.refetch()} />
        ) : (
          // Si las preferencias cambian por fuera (p. ej. el idioma desde la cabecera), el formulario las toma.
          <ProfileForm key={`${me.data.language}|${me.data.timeZone}`} me={me.data} />
        )}
      </Card>
    </>
  );
}

function ProfileForm({ me }: { me: CurrentIdentity }) {
  const { t, i18n } = useTranslation('identity');
  const { locale } = useFormat();
  const update = useUpdateProfile();
  const [language, setLanguage] = useState<string>(matchLanguage([me.language]));
  const [timeZone, setTimeZone] = useState(me.timeZone);
  const unchanged = language === me.language && timeZone === me.timeZone;

  const submit = (event: FormEvent) => {
    event.preventDefault();
    if (unchanged || update.isPending) return;
    // El formulario se remonta al guardar: el aviso va en la promesa, no en las opciones de mutate().
    void update.mutateAsync({ language, timeZone }).then(
      () => toast({ variant: 'success', title: i18n.t('identity:profile.saved') }),
      () => undefined, // Ya se mostró como toast.
    );
  };

  return (
    <form noValidate onSubmit={submit} className="space-y-5">
      <dl className="grid grid-cols-[auto_1fr] gap-x-6 gap-y-2 text-sm">
        <dt className="text-muted-foreground">{t('fields.name')}</dt>
        <dd>{me.displayName}</dd>
        <dt className="text-muted-foreground">{t('fields.email')}</dt>
        <dd>{me.email}</dd>
      </dl>
      <Field label={t('fields.language')} error={fieldErrorMessage(update.error, 'language')}>
        {(c) => <LanguageSelect {...c} value={language} onChange={setLanguage} />}
      </Field>
      <Field
        label={t('fields.timeZone')}
        help={t('profile.timeZoneHelp', { now: formatDateTime(locale, new Date(), timeZone) })}
        error={fieldErrorMessage(update.error, 'timeZone')}
      >
        {(c) => <TimeZoneSelect {...c} value={timeZone} onChange={setTimeZone} />}
      </Field>
      <div className="flex items-center justify-between gap-4">
        <Link to="/account/sessions" className="text-sm text-primary hover:underline">
          {t('sessions.mine')}
        </Link>
        <Button type="submit" disabled={unchanged || update.isPending}>
          {t('common:actions.save')}
        </Button>
      </div>
    </form>
  );
}
