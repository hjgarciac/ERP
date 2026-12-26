import { Clock } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { useFormat } from '@/shared/i18n/useFormat';

/** Avisa si las cifras no son de ahora mismo o si aún faltan; si están al día no muestra nada. */
export function FreshnessNotice({ dataAsOf, building = false }: { dataAsOf: string | null | undefined; building?: boolean }) {
  const { t } = useTranslation();
  const format = useFormat();
  const text = building ? t('freshness.building') : dataAsOf ? t('freshness.asOf', { when: format.dateTime(dataAsOf) }) : null;
  return (
    <div role="status">
      {text ? (
        <p className="mb-4 flex items-center gap-2 rounded-md bg-warning px-3 py-2 text-sm text-warning-foreground">
          <Clock className="size-4 shrink-0" aria-hidden />
          {text}
        </p>
      ) : null}
    </div>
  );
}
