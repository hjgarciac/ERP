import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import type { Session, SessionSource } from './api';
import { useIdempotentMutation } from '@/shared/api/useIdempotentMutation';
import { useFormat } from '@/shared/i18n/useFormat';
import { Button } from '@/shared/ui/button';
import { ConfirmDialog } from '@/shared/ui/confirm-dialog';
import { ErrorState } from '@/shared/ui/ErrorState';
import { Badge, Spinner } from '@/shared/ui/misc';
import { toast } from '@/shared/ui/toast-store';

/** Sesiones activas, con cierre de una o de todas (salvo la actual). */
export function SessionList({ source, canRevoke, revokeAllLabel }: { source: SessionSource; canRevoke: boolean; revokeAllLabel: string }) {
  const { t } = useTranslation('identity');
  const format = useFormat();
  const queryClient = useQueryClient();
  const [confirmAll, setConfirmAll] = useState(false);

  const sessions = useQuery({ queryKey: source.queryKey, queryFn: ({ signal }) => source.list(signal) });
  const revoke = useIdempotentMutation({
    mutationFn: ({ sessionId }: { sessionId: string | null }, key) => source.revoke(sessionId, key),
    onSuccess: (_data, { sessionId }) =>
      toast({ variant: 'success', title: t(sessionId === null ? 'sessions.revokedAll' : 'sessions.revoked') }),
    onSettled: () => queryClient.invalidateQueries({ queryKey: source.queryKey }),
  });

  if (sessions.isPending) return <Spinner label={t('common:table.loading')} />;
  if (sessions.isError) return <ErrorState error={sessions.error} onRetry={() => void sessions.refetch()} />;

  const { items } = sessions.data;
  if (items.length === 0) return <p className="text-sm text-muted-foreground">{t('sessions.empty')}</p>;

  const address = (s: Session) => s.ipAddress ?? t('sessions.unknownAddress');
  return (
    <div className="space-y-3">
      <div className="overflow-x-auto rounded-lg border border-border">
        <table className="w-full border-collapse text-sm">
          <caption className="sr-only">{t('sessions.title')}</caption>
          <thead className="bg-muted/60 text-left text-muted-foreground">
            <tr>
              <th scope="col" className="h-10 px-3 font-medium">{t('sessions.address')}</th>
              <th scope="col" className="h-10 px-3 font-medium">{t('sessions.startedAt')}</th>
              <th scope="col" className="h-10 px-3 font-medium">{t('sessions.lastAccessAt')}</th>
              {canRevoke ? (
                <th scope="col" className="h-10 px-3">
                  <span className="sr-only">{t('sessions.actions')}</span>
                </th>
              ) : null}
            </tr>
          </thead>
          <tbody>
            {items.map((session) => (
              <tr key={session.id} className="border-t border-border">
                <td className="h-11 px-3">
                  {address(session)}
                  {session.isCurrent ? <Badge className="ml-2 border-success/50 text-success">{t('sessions.current')}</Badge> : null}
                </td>
                <td className="px-3 whitespace-nowrap">{format.dateTime(session.startedAt)}</td>
                <td className="px-3 whitespace-nowrap">{format.dateTime(session.lastAccessAt)}</td>
                {canRevoke ? (
                  <td className="px-3 text-right">
                    {session.isCurrent ? null : (
                      <Button
                        variant="outline"
                        size="sm"
                        disabled={revoke.isPending}
                        aria-label={t('sessions.revokeLabel', { address: address(session), date: format.dateTime(session.startedAt) })}
                        onClick={() => revoke.mutate({ sessionId: session.id })}
                      >
                        {t('sessions.revoke')}
                      </Button>
                    )}
                  </td>
                ) : null}
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      {canRevoke && items.some((s) => !s.isCurrent) ? (
        <>
          <Button variant="outline" disabled={revoke.isPending} onClick={() => setConfirmAll(true)}>
            {revokeAllLabel}
          </Button>
          <ConfirmDialog
            open={confirmAll}
            onOpenChange={setConfirmAll}
            title={revokeAllLabel}
            description={t('sessions.revokeAllDescription')}
            confirmLabel={revokeAllLabel}
            destructive
            onConfirm={() => revoke.mutate({ sessionId: null })}
          />
        </>
      ) : null}
    </div>
  );
}
