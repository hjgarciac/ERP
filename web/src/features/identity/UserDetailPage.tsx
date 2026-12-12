import { Link, useParams } from '@tanstack/react-router';
import { ArrowLeft } from 'lucide-react';
import { useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { permissions, userSessions, useUser, useUserAction, type User, type UserAction } from './api';
import { SessionList } from './SessionList';
import { UserRoles } from './UserRoles';
import { UserStatusBadge } from './UserStatusBadge';
import { useMe, usePermissions } from '@/shared/auth/me';
import { useFormat } from '@/shared/i18n/useFormat';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { Button } from '@/shared/ui/button';
import { ConfirmDialog } from '@/shared/ui/confirm-dialog';
import { ErrorState } from '@/shared/ui/ErrorState';
import { Card, PageHeader, Spinner } from '@/shared/ui/misc';
import { toast } from '@/shared/ui/toast-store';

export function UserDetailPage() {
  const { t } = useTranslation('identity');
  const { userId } = useParams({ from: '/app/admin/users/$userId' });
  const user = useUser(userId);
  usePageTitle(user.data?.displayName ?? t('users.title'));

  return (
    <>
      <Link to="/admin/users" className="mb-4 inline-flex items-center gap-1 text-sm text-muted-foreground hover:text-foreground">
        <ArrowLeft className="size-4" aria-hidden />
        {t('users.back')}
      </Link>
      {user.isPending ? (
        <Spinner label={t('common:table.loading')} />
      ) : user.isError && !user.data ? (
        <ErrorState error={user.error} onRetry={() => void user.refetch()} />
      ) : (
        <UserDetail user={user.data} />
      )}
    </>
  );
}

function UserDetail({ user }: { user: User }) {
  const { t } = useTranslation('identity');
  const format = useFormat();
  const can = usePermissions();
  const me = useMe();
  const action = useUserAction(user.id);
  const [confirmBlock, setConfirmBlock] = useState(false);
  // El correo es único en el tenant.
  const isMe = me.data?.email === user.email;

  const run = (name: UserAction) =>
    action.mutate({ action: name }, { onSuccess: () => toast({ variant: 'success', title: t(`actions.done.${name}`, { name: user.displayName }) }) });
  const date = (value: string | null) => (value ? format.dateTime(value) : '—');

  return (
    <div className="space-y-6">
      <PageHeader
        title={user.displayName}
        description={user.email}
        actions={
          <>
            {user.status === 'invited' && can(permissions.usersInvite) ? (
              <Button variant="outline" disabled={action.isPending} onClick={() => run('invitation')}>
                {t('actions.resend')}
              </Button>
            ) : null}
            {user.status === 'blocked' && can(permissions.usersManage) ? (
              <Button disabled={action.isPending} onClick={() => run('activate')}>
                {t('actions.activate')}
              </Button>
            ) : null}
            {user.status !== 'blocked' && !isMe && can(permissions.usersManage) ? (
              <Button variant="destructive" disabled={action.isPending} onClick={() => setConfirmBlock(true)}>
                {t('actions.block')}
              </Button>
            ) : null}
          </>
        }
      />
      <ConfirmDialog
        open={confirmBlock}
        onOpenChange={setConfirmBlock}
        title={t('actions.blockTitle', { name: user.displayName })}
        description={t('actions.blockDescription')}
        confirmLabel={t('actions.block')}
        destructive
        onConfirm={() => run('block')}
      />

      {user.syncStatus === 'failed' ? (
        <p role="alert" className="rounded-md border border-destructive/60 bg-destructive/5 px-3 py-2 text-sm">
          {t('sync.failed', { reason: t(`errors:${user.syncError ?? 'client.unexpected'}`, { defaultValue: user.syncError ?? '' }) })}
        </p>
      ) : null}
      {user.syncStatus === 'pending' ? (
        <p role="status" className="rounded-md border border-border bg-muted px-3 py-2 text-sm text-muted-foreground">
          {t('sync.pending')}
        </p>
      ) : null}

      <Card aria-labelledby="user-data">
        <h2 id="user-data" className="mb-3 font-semibold">
          {t('users.data')}
        </h2>
        <dl className="grid grid-cols-[auto_1fr] gap-x-6 gap-y-2 text-sm">
          <Row label={t('fields.status')}>
            <UserStatusBadge status={user.status} />
          </Row>
          <Row label={t('fields.role')}>{t(user.isAdministrator ? 'fields.administrator' : 'users.member')}</Row>
          <Row label={t('fields.language')}>{user.language}</Row>
          <Row label={t('fields.timeZone')}>{user.timeZone}</Row>
          <Row label={t('fields.invitationSentAt')}>{date(user.invitationSentAt)}</Row>
          <Row label={t('fields.activatedAt')}>{date(user.activatedAt)}</Row>
          {user.blockedAt ? <Row label={t('fields.blockedAt')}>{date(user.blockedAt)}</Row> : null}
        </dl>
      </Card>

      {can(permissions.rolesRead) ? (
        <Card aria-labelledby="user-roles">
          <h2 id="user-roles" className="mb-3 font-semibold">
            {t('access:assignments.title')}
          </h2>
          <UserRoles user={user} />
        </Card>
      ) : null}

      {can(permissions.sessionsRead) ? (
        <Card aria-labelledby="user-sessions">
          <h2 id="user-sessions" className="mb-3 font-semibold">
            {t('sessions.title')}
          </h2>
          <SessionList
            source={userSessions(user.id)}
            canRevoke={can(permissions.sessionsRevoke)}
            revokeAllLabel={t(isMe ? 'sessions.revokeOthers' : 'sessions.revokeAll')}
          />
        </Card>
      ) : null}
    </div>
  );
}

function Row({ label, children }: { label: string; children: ReactNode }) {
  return (
    <>
      <dt className="text-muted-foreground">{label}</dt>
      <dd>{children}</dd>
    </>
  );
}
