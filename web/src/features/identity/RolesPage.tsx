import { Link } from '@tanstack/react-router';
import { Plus } from 'lucide-react';
import { useMemo } from 'react';
import { useTranslation } from 'react-i18next';
import { permissions } from './api';
import { fetchRoles, roleListKey, usePredefinedRoles, type RoleSummary } from './rolesApi';
import { useRoleName } from './useRoleName';
import { usePermissions } from '@/shared/auth/me';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { Button } from '@/shared/ui/button';
import { DataTable } from '@/shared/ui/data-table/DataTable';
import type { DataTableColumn } from '@/shared/ui/data-table/types';
import { ErrorState } from '@/shared/ui/ErrorState';
import { PageHeader, Spinner } from '@/shared/ui/misc';

export function RolesPage() {
  const { t } = useTranslation('access');
  const can = usePermissions();
  usePageTitle(t('roles.title'));

  const columns = useMemo<DataTableColumn<RoleSummary>[]>(
    () => [
      { id: 'name', header: t('roles.name'), cell: (r) => <RoleLink id={r.id} name={r.name} />, csv: (r) => r.name },
      { id: 'description', header: t('roles.descriptionField'), cell: (r) => r.description ?? '—', csv: (r) => r.description },
      {
        id: 'permissions',
        header: t('roles.permissions'),
        align: 'end',
        cell: (r) => r.permissionCount,
        csv: (r) => Number(r.permissionCount),
      },
    ],
    [t],
  );

  return (
    <>
      <PageHeader
        title={t('roles.title')}
        description={t('roles.description')}
        actions={
          can(permissions.rolesManage) ? (
            <Button asChild>
              <Link to="/admin/roles/new">
                <Plus aria-hidden />
                {t('roles.new')}
              </Link>
            </Button>
          ) : null
        }
      />
      <div className="space-y-8">
        <section aria-labelledby="own-roles">
          <h2 id="own-roles" className="mb-3 font-semibold">
            {t('roles.own')}
          </h2>
          <DataTable
            caption={t('roles.own')}
            columns={columns}
            queryKey={roleListKey}
            fetchPage={fetchRoles}
            getRowId={(r) => r.id}
            exportFileName={t('roles.exportFileName')}
          />
        </section>
        <section aria-labelledby="predefined-roles">
          <h2 id="predefined-roles" className="font-semibold">
            {t('roles.predefined')}
          </h2>
          <p className="mt-1 mb-3 text-sm text-muted-foreground">{t('roles.predefinedHelp')}</p>
          <PredefinedRoles />
        </section>
      </div>
    </>
  );
}

function PredefinedRoles() {
  const { t } = useTranslation('access');
  const roleName = useRoleName();
  const roles = usePredefinedRoles();
  if (roles.isPending) return <Spinner label={t('common:table.loading')} />;
  if (roles.isError) return <ErrorState error={roles.error} onRetry={() => void roles.refetch()} />;
  return (
    <ul className="grid gap-3 sm:grid-cols-2 xl:grid-cols-3">
      {roles.data.items.map((role) => (
        <li key={role.id} className="rounded-lg border border-border bg-card p-4">
          <RoleLink id={role.id} name={roleName(role.templateKey, role.name)} />
          <p className="mt-1 text-sm text-muted-foreground">{t(`predefined.${role.templateKey ?? ''}.description`, { defaultValue: '' })}</p>
        </li>
      ))}
    </ul>
  );
}

function RoleLink({ id, name }: { id: string; name: string }) {
  return (
    <Link to="/admin/roles/$roleId" params={{ roleId: id }} className="font-medium text-primary hover:underline">
      {name}
    </Link>
  );
}
