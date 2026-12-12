import { Check, Minus } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { usePlanCatalog, type Plan, type PlanCatalog } from './api';
import { useFormat } from '@/shared/i18n/useFormat';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { ErrorState } from '@/shared/ui/ErrorState';
import { Card, PageHeader, Spinner } from '@/shared/ui/misc';

const limits = ['companies', 'branches', 'users', 'fiscalDocuments', 'storageBytes'] as const;

export function PlansPage() {
  const { t } = useTranslation('platform');
  const catalog = usePlanCatalog();
  usePageTitle(t('plansPage.title'));
  return (
    <>
      <PageHeader title={t('plansPage.title')} description={t('plansPage.description')} />
      {catalog.data ? (
        <PlansTable catalog={catalog.data} />
      ) : catalog.isError ? (
        <ErrorState error={catalog.error} onRetry={() => void catalog.refetch()} />
      ) : (
        <Spinner label={t('common:table.loading')} />
      )}
    </>
  );
}

function PlansTable({ catalog }: { catalog: PlanCatalog }) {
  const { t } = useTranslation('platform');
  const format = useFormat();
  const limit = (plan: Plan, key: (typeof limits)[number]) => {
    const value = plan.included[key];
    if (value === null) return t('limits.unlimited');
    return key === 'storageBytes' ? `${format.number(Number(value) / 1024 ** 3)} GB` : format.number(Number(value));
  };
  return (
    <Card className="overflow-x-auto">
      <table className="w-full text-sm">
        <caption className="sr-only">{t('plansPage.title')}</caption>
        <thead>
          <tr className="border-b border-border">
            <td />
            {catalog.plans.map((p) => (
              <th key={p.code} scope="col" className="px-2 py-2 text-center font-semibold">
                {t(p.nameKey)}
              </th>
            ))}
          </tr>
        </thead>
        <tbody>
          <GroupRow title={t('limits.title')} columns={catalog.plans.length + 1} />
          {limits.map((key) => (
            <tr key={key} className="border-b border-border">
              <th scope="row" className="px-2 py-1.5 text-left font-normal">
                {t(`limits.${key}`)}
              </th>
              {catalog.plans.map((p) => (
                <td key={p.code} className="px-2 py-1.5 text-center tabular-nums">
                  {limit(p, key)}
                </td>
              ))}
            </tr>
          ))}
          {/* Los módulos del núcleo los tienen todos: no ayudan a comparar. */}
          <Inclusions title={t('exceptions.modules')} plans={catalog.plans} group="modules" items={catalog.modules.filter((m) => !m.isCore)} />
          <Inclusions title={t('exceptions.features')} plans={catalog.plans} group="features" items={catalog.features} />
        </tbody>
      </table>
    </Card>
  );
}

function GroupRow({ title, columns }: { title: string; columns: number }) {
  return (
    <tr>
      <th
        colSpan={columns}
        scope="colgroup"
        className="bg-muted/50 px-2 py-1.5 text-left text-xs font-semibold tracking-wide text-muted-foreground uppercase"
      >
        {title}
      </th>
    </tr>
  );
}

function Inclusions({
  title,
  plans,
  group,
  items,
}: {
  title: string;
  plans: Plan[];
  group: 'modules' | 'features';
  items: { code: string; nameKey: string }[];
}) {
  const { t } = useTranslation('platform');
  return (
    <>
      <GroupRow title={title} columns={plans.length + 1} />
      {items.map((item) => (
        <tr key={item.code} className="border-b border-border last:border-0">
          <th scope="row" className="px-2 py-1.5 text-left font-normal">
            {t(item.nameKey)}
          </th>
          {plans.map((p) => {
            const included = p[group].includes(item.code);
            const Icon = included ? Check : Minus;
            return (
              <td key={p.code} className="px-2 py-1.5 text-center">
                <Icon className={included ? 'mx-auto size-4 text-primary' : 'mx-auto size-4 text-muted-foreground'} aria-hidden />
                <span className="sr-only">{t(included ? 'plansPage.included' : 'tenant.notIncluded')}</span>
              </td>
            );
          })}
        </tr>
      ))}
    </>
  );
}
