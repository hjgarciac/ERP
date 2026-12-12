import { Link } from '@tanstack/react-router';
import { useMemo } from 'react';
import { useTranslation } from 'react-i18next';
import { fetchTenants, tenantListKey, type Tenant } from './api';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { DataTable } from '@/shared/ui/data-table/DataTable';
import type { DataTableColumn } from '@/shared/ui/data-table/types';
import { PageHeader } from '@/shared/ui/misc';

export function TenantsPage() {
  const { t } = useTranslation('platform');
  usePageTitle(t('tenants.title'));
  const columns = useMemo<DataTableColumn<Tenant>[]>(
    () => [
      {
        id: 'name',
        header: t('tenants.name'),
        cell: (tenant) => (
          <Link to="/platform/tenants/$tenantId" params={{ tenantId: tenant.id }} className="font-medium text-primary hover:underline">
            {tenant.name}
          </Link>
        ),
      },
      { id: 'plan', header: t('tenants.plan'), cell: (tenant) => t(`plans.names.${tenant.planCode}`, { defaultValue: tenant.planCode }) },
      { id: 'status', header: t('tenants.status'), cell: (tenant) => t(`tenants.statuses.${tenant.status}`, { defaultValue: tenant.status }) },
      { id: 'region', header: t('tenants.region'), cell: (tenant) => tenant.region },
    ],
    [t],
  );
  return (
    <>
      <PageHeader title={t('tenants.title')} description={t('tenants.description')} />
      <DataTable caption={t('tenants.title')} columns={columns} queryKey={tenantListKey} fetchPage={fetchTenants} getRowId={(x) => x.id} />
    </>
  );
}
