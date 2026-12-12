import { TriangleAlert } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import type { Usage } from './api';
import { useFormat } from '@/shared/i18n/useFormat';
import { Badge } from '@/shared/ui/misc';

/** Consumo del mes y de los anteriores frente a lo incluido en el plan. Pasarse no bloquea nada. */
export function UsageTable({ usage }: { usage: Usage }) {
  const { t } = useTranslation('platform');
  const format = useFormat();
  const months = usage.metrics[0]?.months.map((m) => m.period) ?? [];
  const amount = (metric: string, value: number | string) =>
    metric === 'storage_bytes'
      ? `${format.number(Number(value) / 1024 ** 3, { maximumFractionDigits: 2 })} GB`
      : format.number(Number(value));

  return (
    <div className="overflow-x-auto">
      <table className="w-full text-sm">
        <caption className="sr-only">{t('usage.title')}</caption>
        <thead>
          <tr className="border-b border-border text-left">
            <th scope="col" className="py-2 pr-4 font-medium">
              {t('usage.metric')}
            </th>
            <th scope="col" className="py-2 pr-4 text-right font-medium">
              {t('usage.included')}
            </th>
            {months.map((period) => (
              <th key={period} scope="col" className="py-2 pr-4 text-right font-medium whitespace-nowrap">
                {format.date(period, { month: 'short', year: 'numeric' })}
              </th>
            ))}
          </tr>
        </thead>
        <tbody>
          {usage.metrics.map((metric) => (
            <tr key={metric.metric} className="border-b border-border last:border-0">
              <th scope="row" className="py-2 pr-4 text-left font-normal">
                {t(`usage.metrics.${metric.metric}`, { defaultValue: metric.metric })}
              </th>
              <td className="py-2 pr-4 text-right whitespace-nowrap tabular-nums">
                {metric.included === null ? t('limits.unlimited') : amount(metric.metric, metric.included)}
              </td>
              {metric.months.map((month) => (
                <td key={month.period} className="py-2 pr-4 text-right whitespace-nowrap tabular-nums">
                  {amount(metric.metric, month.value)}
                  {month.alertedAt ? (
                    <Badge className="ml-2 gap-1">
                      <TriangleAlert className="size-3" aria-hidden />
                      {t('usage.alerted')}
                    </Badge>
                  ) : null}
                </td>
              ))}
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}
