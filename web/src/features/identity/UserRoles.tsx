import { useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { permissions, type User } from './api';
import { useAssignableRoles, useAssignRole, useUnassignRole, useUserRoles, type UserRole } from './rolesApi';
import { useRoleName } from './useRoleName';
import { fieldErrorMessage } from '@/shared/api/queryClient';
import { usePermissions } from '@/shared/auth/me';
import { useOrgContext, type OrgContext } from '@/shared/layout/org';
import { Button } from '@/shared/ui/button';
import { ConfirmDialog } from '@/shared/ui/confirm-dialog';
import { Dialog, DialogClose, DialogContent, DialogDescription, DialogTitle } from '@/shared/ui/dialog';
import { ErrorState } from '@/shared/ui/ErrorState';
import { Field } from '@/shared/ui/field';
import { NativeSelect } from '@/shared/ui/input';
import { Spinner } from '@/shared/ui/misc';
import { toast } from '@/shared/ui/toast-store';

const scopeKinds = ['company', 'branch', 'warehouse'] as const;
type ScopeKind = (typeof scopeKinds)[number];

interface ScopeOption {
  id: string;
  name: string;
  isActive: boolean;
}

/** Empresas, sucursales y almacenes con un nombre que los distingue: los de abajo llevan delante a qué pertenecen. */
function scopeOptions(context: OrgContext | undefined): Record<ScopeKind, ScopeOption[]> {
  const company = (context?.companies ?? []).map((c) => ({ id: c.id, name: c.legalName, isActive: c.isActive }));
  const within = (parents: ScopeOption[], parentId: string, name: string) => {
    const parent = parents.find((p) => p.id === parentId);
    return parent ? `${parent.name} · ${name}` : name;
  };
  const branch = (context?.branches ?? []).map((b) => ({ id: b.id, name: within(company, b.companyId, b.name), isActive: b.isActive }));
  const warehouse = (context?.warehouses ?? []).map((w) => ({ id: w.id, name: within(branch, w.branchId, w.name), isActive: w.isActive }));
  return { company, branch, warehouse };
}

/** Roles de un usuario, cada uno con su alcance. */
export function UserRoles({ user }: { user: User }) {
  const { t } = useTranslation('access');
  const roleName = useRoleName();
  const canAssign = usePermissions()(permissions.rolesAssign);
  const roles = useUserRoles(user.id);
  const unassign = useUnassignRole(user.id);
  const scopes = scopeOptions(useOrgContext().data);
  const [assigning, setAssigning] = useState(false);
  const [removing, setRemoving] = useState<UserRole | null>(null);

  if (roles.isPending) return <Spinner label={t('common:table.loading')} />;
  if (roles.isError) return <ErrorState error={roles.error} onRetry={() => void roles.refetch()} />;

  const nameOf = (r: UserRole) => roleName(r.templateKey, r.roleName);
  // Fuera del alcance de quien mira no hay nombre que mostrar: queda el identificador.
  const scopeOf = (r: UserRole) =>
    r.scopeKind
      ? `${t(`scope.${r.scopeKind}`)}: ${scopes[r.scopeKind as ScopeKind].find((s) => s.id === r.scopeId)?.name ?? r.scopeId ?? ''}`
      : t('scope.tenant');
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
  const context = useOrgContext();
  const [roleId, setRoleId] = useState('');
  const [scopeKind, setScopeKind] = useState<ScopeKind | ''>('');
  const [scopeId, setScopeId] = useState('');

  if (roles.isPending) return <Spinner label={t('common:table.loading')} />;
  if (roles.isError) return <ErrorState error={roles.error} onRetry={() => void roles.refetch()} />;

  const administrator = roles.data.find((r) => r.id === roleId)?.templateKey === 'administrator';
  const kind = administrator ? '' : scopeKind;
  const choices = kind ? scopeOptions(context.data)[kind].filter((s) => s.isActive) : [];
  const submit = (event: FormEvent) => {
    event.preventDefault();
    if (assign.isPending) return;
    assign.mutate(
      { roleId, scopeKind: kind || null, scopeId: kind ? scopeId : null },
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
          <NativeSelect {...c} value={kind} disabled={administrator} onChange={(e) => {
              setScopeKind(e.target.value as ScopeKind | '');
              setScopeId('');
            }}>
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
        <Field
          label={t(`scope.${kind}`)}
          help={context.isSuccess && choices.length === 0 ? t('assignments.noScope') : undefined}
          error={fieldErrorMessage(assign.error, 'scopeId')}
        >
          {(c) => (
            <NativeSelect {...c} required value={scopeId} onChange={(e) => setScopeId(e.target.value)}>
              <option value="">{t(`assignments.chooseScope.${kind}`)}</option>
              {choices.map((s) => (
                <option key={s.id} value={s.id}>
                  {s.name}
                </option>
              ))}
            </NativeSelect>
          )}
        </Field>
      ) : null}
      <div className="flex justify-end gap-2 pt-2">
        <DialogClose asChild>
          <Button variant="outline">{t('common:actions.cancel')}</Button>
        </DialogClose>
        <Button type="submit" disabled={assign.isPending || !roleId || (kind !== '' && !scopeId)}>
          {t('assignments.submit')}
        </Button>
      </div>
    </form>
  );
}
