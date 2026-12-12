import { useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { usePlatformFlags, useSetRollout, type PlatformFlag } from './api';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { Button } from '@/shared/ui/button';
import { ErrorState } from '@/shared/ui/ErrorState';
import { Field } from '@/shared/ui/field';
import { Input } from '@/shared/ui/input';
import { Card, PageHeader, Spinner } from '@/shared/ui/misc';
import { toast } from '@/shared/ui/toast-store';

export function FlagsPage() {
  const { t } = useTranslation('platform');
  const flags = usePlatformFlags();
  usePageTitle(t('flagsPage.title'));
  return (
    <>
      <PageHeader title={t('flagsPage.title')} description={t('flagsPage.description')} />
      {flags.data ? (
        <div className="max-w-3xl space-y-4">
          {flags.data.flags.map((flag) => (
            // La clave reinicia el formulario con lo que quedó guardado.
            <RolloutForm key={`${flag.name}:${flag.percentage}`} flag={flag} />
          ))}
        </div>
      ) : flags.isError ? (
        <ErrorState error={flags.error} onRetry={() => void flags.refetch()} />
      ) : (
        <Spinner label={t('common:table.loading')} />
      )}
    </>
  );
}

function RolloutForm({ flag }: { flag: PlatformFlag }) {
  const { t } = useTranslation('platform');
  const save = useSetRollout(flag.name);
  const [percentage, setPercentage] = useState(String(flag.percentage));
  const name = t(flag.descriptionKey, { defaultValue: flag.name });
  const submit = (event: FormEvent) => {
    event.preventDefault();
    if (save.isPending) return;
    save.mutate({ percentage: Number(percentage) }, { onSuccess: () => toast({ variant: 'success', title: t('saved') }) });
  };
  return (
    <Card>
      <form onSubmit={submit} aria-label={name} className="flex flex-wrap items-end justify-between gap-3">
        <div>
          <h2 className="font-medium">{name}</h2>
          <p className="text-xs text-muted-foreground">{flag.name}</p>
        </div>
        <div className="flex items-end gap-2">
          <div className="w-36">
            <Field label={t('flagsPage.percentage')}>
              {(c) => (
                <Input
                  {...c}
                  type="number"
                  min={0}
                  max={100}
                  step={1}
                  required
                  value={percentage}
                  onChange={(e) => setPercentage(e.target.value)}
                />
              )}
            </Field>
          </div>
          <Button type="submit" disabled={save.isPending || percentage === String(flag.percentage)}>
            {t('common:actions.save')}
          </Button>
        </div>
      </form>
    </Card>
  );
}
