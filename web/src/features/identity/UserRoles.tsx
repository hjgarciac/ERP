import { useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { permissions, type User } from './api';
import { useAssignableRoles, useAssignRole, useUnassignRole, useUserRoles, type UserRole } from './rolesApi';
import { useRoleName } from './useRoleName';
import { fieldErrorMessage } from '@/shared/api/queryClient';
import { usePermissions } from '@/shared/auth/me';
import { Button } from '@/shared/ui/button';
import { ConfirmDialog } from '@/shared/ui/confirm-dialog';
import { Dialog, DialogClose, DialogContent, DialogDescription, DialogTitle } from '@/shared/ui/dialog';
import { ErrorState } from '@/shared/ui/ErrorState';
import { Field } from '@/shared/ui/field';
import { Input, NativeSelect } from '@/shared/ui/input';
import { Spinner } from '@/shared/ui/misc';
import { toast } from '@/shared/ui/toast-store';

const scopeKinds = ['company', 'branch', 'warehouse'] as const;
const isUuid = (value: string) => /^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i.test(value.trim());

/** Roles de un usuario, cada uno con su alcance. */
export function UserRoles({ user }: { user: User }) {
  const { t } = useTranslation('access');
  const roleName = useRoleName();
  const canAssign = usePermissions()(permissions.rolesAssign);
  const roles = useUserRoles(user.id);
  const unassign = useUnassignRole(user.id);
  const [assigning, setAssigning] = useState(false);
  const [removing, setRemoving] = useState<UserRole | null>(null);

  if (roles.isPending) return <Spinner label={t('common:table.loading')} />;
  if (roles.isError) return <ErrorState error={roles.error} onRetry={() => void roles.refetch()} />;

  const nameOf = (r: UserRole) => roleName(r.templateKey, r.roleName);
  const scopeOf = (r: UserRole) => (r.scopeKind ? `${t(`scope.${r.scopeKind}`)} ${r.scopeId ?? ''}` : t('scope.tenant'));
  return (
    <div className="space-y-3">
      {roles.data.items.length === 0 ? (
        <p className="text-sm text-muted-foreground">{t('assignments.empty')}</p>
      ) : (
        <div className="overflow-x-auto rounded-lg border border-border">
          <table className="w-full border-collapse text-sm">
            <caption className="sr-only">{t('assignments.title')}</caption>
            <thead className="bg-muted/60 text-left text-muted-foreground">
              <tr>
                <th scope="col" className="h-10 px-3 font-medium">
                  {t('assignments.role')}
                </th>
                <th scope="col" className="h-10 px-3 font-medium">
                  {t('assignments.scope')}
                </th>
                {canAssign ? (
                  <th scope="col" className="h-10 px-3">
                    <span className="sr-only">{t('assignments.actions')}</span>
                  </th>
                ) : null}
              </tr>
            </thead>
            <tbody>
              {roles.data.items.map((r) => (
                <tr key={r.id} className="border-t border-border">
                  <td className="h-11 px-3">{nameOf(r)}</td>
                  <td className="px-3">{scopeOf(r)}</td>
                  {canAssign ? (
                    <td className="px-3 text-right">
                      <Button
                        variant="outline"
                        size="sm"
                        disabled={unassign.isPending}
                        aria-label={t('assignments.removeLabel', { role: nameOf(r), scope: scopeOf(r) })}
                        onClick={() => setRemoving(r)}
                      >
                        {t('assignments.remove')}
                      </Button>
                    </td>
                  ) : null}
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      {canAssign ? (
        <>
          <Button variant="outline" onClick={() => setAssigning(true)}>
            {t('assignments.assign')}
          </Button>
          <Dialog open={assigning} onOpenChange={setAssigning}>
            <DialogContent>
              <DialogTitle>{t('assignments.assign')}</DialogTitle>
              <DialogDescription className="mt-1 mb-4">{t('assignments.assignDescription', { name: user.displayName })}</DialogDescription>
              <AssignForm user={user} onDone={() => setAssigning(false)} />
            </DialogContent>
          </Dialog>
          {removing ? (
            <ConfirmDialog
              open
              onOpenChange={(open) => {
                if (!open) setRemoving(null);
              }}
              title={t('assignments.removeTitle', { role: nameOf(removing), name: user.displayName })}
              description={t('assignments.removeDescription')}
              confirmLabel={t('assignments.remove')}
              destructive
              onConfirm={() =>
                unassign.mutate(
                  { assignmentId: removing.id },
                  { onSuccess: () => toast({ variant: 'success', title: t('assignments.removed') }) },
                )
              }
            />
          ) : null}
        </>
      ) : null}
    </div>
  );
}

function AssignForm({ user, onDone }: { user: User; onDone: () => void }) {
  const { t } = useTranslation('access');
  const roleName = useRoleName();
  const roles = useAssignableRoles();
  const assign = useAssignRole(user.id);
  const [roleId, setRoleId] = useState('');
  const [scopeKind, setScopeKind] = useState('');
  const [scopeId, setScopeId] = useState('');

  if (roles.isPending) return <Spinner label={t('common:table.loading')} />;
  if (roles.isError) return <ErrorState error={roles.error} onRetry={() => void roles.refetch()} />;

  const administrator = roles.data.find((r) => r.id === roleId)?.templateKey === 'administrator';
  const kind = administrator ? '' : scopeKind;
  const submit = (event: FormEvent) => {
    event.preventDefault();
    if (assign.isPending) return;
    assign.mutate(
      { roleId, scopeKind: kind || null, scopeId: kind ? scopeId.trim() : null },
      {
        onSuccess: () => {
          toast({ variant: 'success', title: t('assignments.assigned') });
          onDone();
        },
      },
    );
  };

  return (
    <form noValidate onSubmit={submit} className="space-y-4">
      {assign.error ? <ErrorState error={assign.error} /> : null}
      <Field label={t('assignments.role')}>
        {(c) => (
          <NativeSelect {...c} value={roleId} onChange={(e) => setRoleId(e.target.value)}>
            <option value="" disabled>
              {t('assignments.chooseRole')}
            </option>
            {roles.data.map((r) => (
              <option key={r.id} value={r.id}>
                {roleName(r.templateKey, r.name)}
              </option>
            ))}
          </NativeSelect>
        )}
      </Field>
      <Field label={t('assignments.scope')} help={t(administrator ? 'assignments.administratorScope' : 'assignments.scopeHelp')}>
        {(c) => (
          <NativeSelect {...c} value={kind} disabled={administrator} onChange={(e) => setScopeKind(e.target.value)}>
            <option value="">{t('scope.tenant')}</option>
            {scopeKinds.map((k) => (
              <option key={k} value={k}>
                {t(`scope.${k}`)}
              </option>
            ))}
          </NativeSelect>
        )}
      </Field>
      {kind ? (
        // Provisional: P13 traerá las empresas, sucursales y almacenes, y esto será una lista.
        <Field label={t('assignments.scopeId')} help={t('assignments.scopeIdHelp')} error={fieldErrorMessage(assign.error, 'scopeId')}>
          {(c) => <Input {...c} autoComplete="off" required value={scopeId} onChange={(e) => setScopeId(e.target.value)} />}
        </Field>
      ) : null}
      <div className="flex justify-end gap-2 pt-2">
        <DialogClose asChild>
          <Button variant="outline">{t('common:actions.cancel')}</Button>
        </DialogClose>
        <Button type="submit" disabled={assign.isPending || !roleId || (kind !== '' && !isUuid(scopeId))}>
          {t('assignments.submit')}
        </Button>
      </div>
    </form>
  );
}
