import { Link, useParams } from '@tanstack/react-router';
import { ArrowLeft } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import {
  usePlanCatalog,
  useTenant,
  useTenantChange,
  useTenantFlags,
  useTenantUsage,
  type PlanCatalog,
  type TenantDetail,
  type TenantFlag,
} from './api';
import { TenantExtras } from './TenantExtras';
import { UsageTable } from './UsageTable';
import { useFormat } from '@/shared/i18n/useFormat';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { Button } from '@/shared/ui/button';
import { ConfirmDialog } from '@/shared/ui/confirm-dialog';
import { ErrorState } from '@/shared/ui/ErrorState';
import { Field } from '@/shared/ui/field';
import { NativeSelect } from '@/shared/ui/input';
import { Badge, Card, PageHeader, Spinner } from '@/shared/ui/misc';
import { toast } from '@/shared/ui/toast-store';

export function TenantPage() {
  const { tenantId } = useParams({ from: '/platform/tenants/$tenantId' });
  const { t } = useTranslation('platform');
  const tenant = useTenant(tenantId);
  const catalog = usePlanCatalog();
  const usage = useTenantUsage(tenantId);
  usePageTitle(tenant.data?.name ?? t('tenants.title'));

  return (
    <>
      <Link to="/platform" className="mb-3 inline-flex items-center gap-1 text-sm text-primary hover:underline">
        <ArrowLeft className="size-4" aria-hidden />
        {t('tenants.back')}
      </Link>
      {tenant.data && catalog.data ? (
        <>
          <PageHeader
            title={tenant.data.name}
            description={`${t(`tenants.statuses.${tenant.data.status}`, { defaultValue: tenant.data.status })} · ${tenant.data.region}`}
          />
          <div className="grid gap-4 xl:grid-cols-2">
            <PlanCard key={tenant.data.planCode} tenant={tenant.data} catalog={catalog.data} />
            <EntitlementsCard tenant={tenant.data} catalog={catalog.data} />
            <TenantExtras tenant={tenant.data} catalog={catalog.data} />
            <Card className="xl:col-span-2">
              <h2 className="mb-3 font-semibold">{t('usage.title')}</h2>
              {usage.data ? (
                <UsageTable usage={usage.data} />
              ) : usage.isError ? (
                <ErrorState error={usage.error} onRetry={() => void usage.refetch()} />
              ) : (
                <Spinner label={t('common:table.loading')} />
              )}
            </Card>
            <FlagsCard tenantId={tenantId} />
          </div>
        </>
      ) : tenant.isError || catalog.isError ? (
        <ErrorState
          error={tenant.error ?? catalog.error}
          onRetry={() => {
            void tenant.refetch();
            void catalog.refetch();
          }}
        />
      ) : (
        <Spinner label={t('common:table.loading')} />
      )}
    </>
  );
}

function PlanCard({ tenant, catalog }: { tenant: TenantDetail; catalog: PlanCatalog }) {
  const { t } = useTranslation('platform');
  const format = useFormat();
  const change = useTenantChange(tenant.id);
  const [plan, setPlan] = useState(tenant.planCode ?? '');
  const [confirming, setConfirming] = useState(false);
  const current = catalog.plans.find((p) => p.code === tenant.planCode);
  const next = catalog.plans.find((p) => p.code === plan);
  // Lo que deja de ver de inmediato: lo importante antes de bajar de plan.
  const lost = current && next ? current.modules.filter((m) => !next.modules.includes(m)) : [];
  const name = (code: string) => t(`plans.names.${code}`, { defaultValue: code });

  return (
    <Card>
      <h2 className="mb-3 font-semibold">{t('tenants.plan')}</h2>
      <div className="flex items-end gap-2">
        <div className="flex-1">
          <Field label={t('tenant.planLabel')}>
            {(c) => (
              <NativeSelect {...c} value={plan} disabled={change.isPending} onChange={(e) => setPlan(e.target.value)}>
                {tenant.planCode === null ? <option value="">—</option> : null}
                {catalog.plans.map((p) => (
                  <option key={p.code} value={p.code}>
                    {name(p.code)}
                  </option>
                ))}
              </NativeSelect>
            )}
          </Field>
        </div>
        <Button disabled={change.isPending || !plan || plan === tenant.planCode} onClick={() => setConfirming(true)}>
          {t('tenant.changePlan')}
        </Button>
      </div>
      <h3 className="mt-4 mb-1 text-sm font-medium">{t('tenant.history')}</h3>
      <ul className="space-y-1 text-sm text-muted-foreground">
        {tenant.planHistory.map((period) => (
          <li key={period.validFrom}>
            {name(period.planCode)} · {format.dateTime(period.validFrom)}
            {period.validTo ? ` – ${format.dateTime(period.validTo)}` : ''}
          </li>
        ))}
      </ul>
      <ConfirmDialog
        open={confirming}
        onOpenChange={setConfirming}
        title={t('tenant.changePlanTitle', { tenant: tenant.name, plan: name(plan) })}
        description={
          lost.length > 0
            ? t('tenant.changePlanLoses', { modules: lost.map((m) => t(`plans.modules.${m}`, { defaultValue: m })).join(', ') })
            : t('tenant.changePlanDescription')
        }
        destructive={lost.length > 0}
        confirmLabel={t('tenant.changePlan')}
        onConfirm={() =>
          change.mutate({ kind: 'plan', body: { plan } }, { onSuccess: () => toast({ variant: 'success', title: t('saved') }) })
        }
      />
    </Card>
  );
}

function EntitlementsCard({ tenant, catalog }: { tenant: TenantDetail; catalog: PlanCatalog }) {
  const { t } = useTranslation('platform');
  return (
    <Card>
      <h2 className="mb-1 font-semibold">{t('tenant.entitlements')}</h2>
      <p className="mb-3 text-sm text-muted-foreground">{t('tenant.entitlementsHelp')}</p>
      <ul className="space-y-2 text-sm">
        {catalog.modules.map((module) => {
          const included = tenant.modules.includes(module.code);
          const features = catalog.features.filter((f) => f.moduleCode === module.code && tenant.features.includes(f.code));
          return (
            <li key={module.code} className="flex flex-wrap items-center gap-2">
              <span className={included ? 'font-medium' : 'text-muted-foreground'}>{t(module.nameKey)}</span>
              {included ? null : <Badge>{t('tenant.notIncluded')}</Badge>}
              {features.map((f) => (
                <Badge key={f.code} className="bg-accent">
                  {t(f.nameKey)}
                </Badge>
              ))}
            </li>
          );
        })}
      </ul>
    </Card>
  );
}

function FlagsCard({ tenantId }: { tenantId: string }) {
  const { t } = useTranslation('platform');
  const flags = useTenantFlags(tenantId);
  return (
    <Card className="xl:col-span-2">
      <h2 className="mb-1 font-semibold">{t('flagsPage.title')}</h2>
      <p className="mb-3 text-sm text-muted-foreground">{t('flagsPage.tenantDescription')}</p>
      {flags.data ? (
        <ul className="space-y-3">
          {flags.data.flags.map((flag) => (
            <FlagRow key={flag.name} tenantId={tenantId} flag={flag} />
          ))}
        </ul>
      ) : flags.isError ? (
        <ErrorState error={flags.error} onRetry={() => void flags.refetch()} />
      ) : (
        <Spinner label={t('common:table.loading')} />
      )}
    </Card>
  );
}

function FlagRow({ tenantId, flag }: { tenantId: string; flag: TenantFlag }) {
  const { t } = useTranslation('platform');
  const change = useTenantChange(tenantId);
  const decision = change.isPending && change.variables.kind === 'flag' ? change.variables.enabled : flag.decision;
  const name = t(flag.descriptionKey, { defaultValue: flag.name });
  return (
    <li className="flex flex-wrap items-end justify-between gap-3">
      <div>
        <p className="text-sm font-medium">{name}</p>
        <p className="text-xs text-muted-foreground">
          {t(flag.enabled ? 'flagsPage.enabledNow' : 'flagsPage.disabledNow')} · {t('flagsPage.rollout', { percentage: flag.percentage })}
        </p>
      </div>
      <NativeSelect
        aria-label={name}
        className="w-auto"
        value={String(decision)}
        disabled={change.isPending}
        onChange={(e) =>
          change.mutate({ kind: 'flag', flag: flag.name, enabled: e.target.value === 'null' ? null : e.target.value === 'true' })
        }
      >
        <option value="null">{t('flagsPage.byRollout')}</option>
        <option value="true">{t('flagsPage.on')}</option>
        <option value="false">{t('flagsPage.off')}</option>
      </NativeSelect>
    </li>
  );
}
