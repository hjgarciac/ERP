import { Link } from '@tanstack/react-router';
import { UserPlus } from 'lucide-react';
import { useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { fetchUsers, permissions, userListKey, type User } from './api';
import { InviteUserDialog } from './InviteUserDialog';
import { UserStatusBadge } from './UserStatusBadge';
import { useMe, usePermissions } from '@/shared/auth/me';
import { useFormat } from '@/shared/i18n/useFormat';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { Button } from '@/shared/ui/button';
import { DataTable } from '@/shared/ui/data-table/DataTable';
import type { DataTableColumn } from '@/shared/ui/data-table/types';
import { PageHeader } from '@/shared/ui/misc';

const statuses = ['invited', 'active', 'blocked'] as const;

export function UsersPage() {
  const { t } = useTranslation('identity');
  const format = useFormat();
  const can = usePermissions();
  const me = useMe();
  const [inviting, setInviting] = useState(false);
  usePageTitle(t('users.title'));

  const columns = useMemo<DataTableColumn<User>[]>(() => {
    const role = (u: User) => t(u.isAdministrator ? 'fields.administrator' : 'users.member');
    return [
      {
        id: 'displayName',
        header: t('fields.name'),
        sortable: true,
        cell: (u) => (
          <Link to="/admin/users/$userId" params={{ userId: u.id }} className="font-medium text-primary hover:underline">
            {u.displayName}
          </Link>
        ),
        csv: (u) => u.displayName,
      },
      { id: 'email', header: t('fields.email'), sortable: true, cell: (u) => u.email, csv: (u) => u.email },
      { id: 'role', header: t('fields.role'), cell: role, csv: role },
      {
        id: 'status',
        header: t('fields.status'),
        cell: (u) => <UserStatusBadge status={u.status} />,
        filter: { type: 'select', options: statuses.map((s) => ({ value: s, label: t(`users.status.${s}`) })) },
        csv: (u) => t(`users.status.${u.status}`),
      },
      {
        id: 'activatedAt',
        header: t('fields.activatedAt'),
        cell: (u) => (u.activatedAt ? format.dateTime(u.activatedAt) : '—'),
        csv: (u) => u.activatedAt,
      },
    ];
  }, [t, format]);

  return (
    <>
      <PageHeader
        title={t('users.title')}
        description={t('users.description')}
        actions={
          can(permissions.usersInvite) ? (
            <Button onClick={() => setInviting(true)}>
              <UserPlus aria-hidden />
              {t('invite.title')}
            </Button>
          ) : null
        }
      />
      <DataTable
        caption={t('users.title')}
        columns={columns}
        queryKey={userListKey}
        fetchPage={fetchUsers}
        getRowId={(u) => u.id}
        exportFileName={t('users.exportFileName')}
        initialSort={{ columnId: 'displayName', direction: 'asc' }}
      />
      {me.data ? <InviteUserDialog open={inviting} onOpenChange={setInviting} me={me.data} /> : null}
    </>
  );
}
