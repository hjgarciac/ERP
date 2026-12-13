import { Link, useNavigate, useParams, useSearch } from '@tanstack/react-router';
import { ArrowLeft } from 'lucide-react';
import { useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { permissions } from './api';
import { PermissionMatrix } from './PermissionMatrix';
import { useAccessCatalog, useDeleteRole, useRole, useSaveRole, type AccessCatalog, type Role, type RoleLimit } from './rolesApi';
import { useRoleName } from './useRoleName';
import { fieldErrorMessage } from '@/shared/api/queryClient';
import { usePermissions } from '@/shared/auth/me';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { Button } from '@/shared/ui/button';
import { ConfirmDialog } from '@/shared/ui/confirm-dialog';
import { ErrorState } from '@/shared/ui/ErrorState';
import { Field } from '@/shared/ui/field';
import { Input } from '@/shared/ui/input';
import { Card, PageHeader, Spinner } from '@/shared/ui/misc';
import { toast } from '@/shared/ui/toast-store';

export function RolePage() {
  const { roleId } = useParams({ from: '/app/admin/roles/$roleId' });
  return <RoleLoader roleId={roleId} />;
}

/** Desde cero o a partir de otro rol (`?from=`), que es como se personaliza uno predefinido. */
export function NewRolePage() {
  const { from } = useSearch({ from: '/app/admin/roles/new' });
  return <RoleLoader roleId={from} copy />;
}

function RoleLoader({ roleId, copy = false }: { roleId: string | undefined; copy?: boolean }) {
  const { t } = useTranslation('access');
  const catalog = useAccessCatalog();
  const role = useRole(roleId);
  const failed = catalog.isError ? catalog : role.isError && !role.data ? role : null;

  return (
    <>
      <Link to="/admin/roles" className="mb-4 inline-flex items-center gap-1 text-sm text-muted-foreground hover:text-foreground">
        <ArrowLeft className="size-4" aria-hidden />
        {t('roles.back')}
      </Link>
      {failed ? (
        <ErrorState error={failed.error} onRetry={() => void failed.refetch()} />
      ) : !catalog.data || (roleId !== undefined && !role.data) ? (
        <Spinner label={t('common:table.loading')} />
      ) : (
        // Otra versión del rol (guardada aquí o por otra persona) vuelve a llenar el formulario.
        <RoleEditor
          key={copy ? `copy:${roleId ?? ''}` : `${roleId ?? ''}:${role.data?.version ?? ''}`}
          catalog={catalog.data}
          source={role.data}
          role={copy ? undefined : role.data}
        />
      )}
    </>
  );
}

interface LimitInput {
  maximum: string;
  currency: string;
}

/** El importe llega como texto exacto con todos sus decimales ("500.0000"); nunca pasa por number. */
const withoutTrailingZeros = (value: string) => (value.includes('.') ? value.replace(/\.?0+$/, '') : value);

const toInputs = (limits: RoleLimit[]): Record<string, LimitInput> =>
  Object.fromEntries(limits.map((l) => [l.key ?? '', { maximum: withoutTrailingZeros(String(l.maximum ?? '')), currency: l.currency ?? '' }]));

/** `source`: de dónde sale el contenido inicial. `role`: el rol que se edita; sin él, se crea uno. */
function RoleEditor({ catalog, source, role }: { catalog: AccessCatalog; source: Role | undefined; role: Role | undefined }) {
  const { t } = useTranslation('access');
  const roleName = useRoleName();
  const navigate = useNavigate();
  const can = usePermissions();
  const save = useSaveRole(role);
  const remove = useDeleteRole();
  const [confirmDelete, setConfirmDelete] = useState(false);

  const sourceName = source ? roleName(source.templateKey, source.name) : '';
  const [name, setName] = useState(role ? sourceName : source ? t('roles.copyOf', { name: sourceName }) : '');
  const [description, setDescription] = useState(source?.description ?? '');
  const [selected, setSelected] = useState<ReadonlySet<string>>(new Set(source?.permissions));
  const [limits, setLimits] = useState(toInputs(source?.limits ?? []));

  const predefined = role?.templateKey ?? null;
  const canManage = can(permissions.rolesManage);
  const readOnly = predefined !== null || !canManage;
  const title = role ? sourceName : t('roles.new');
  usePageTitle(title);

  const submit = (event: FormEvent) => {
    event.preventDefault();
    if (save.isPending || readOnly) return;
    save.mutate(
      {
        name,
        description: description.trim() || null,
        permissions: [...selected],
        limits: catalog.limits.flatMap(({ key, kind }) => {
          const limit = limits[key];
          return limit?.maximum ? [{ key, maximum: limit.maximum, currency: kind === 'amount' ? limit.currency || null : null }] : [];
        }),
      },
      {
        onSuccess: (saved) => {
          if (!role) void navigate({ to: '/admin/roles/$roleId', params: { roleId: saved.id }, replace: true });
        },
      },
    );
  };

  const nameError = fieldErrorMessage(save.error, 'name');
  const descriptionError = fieldErrorMessage(save.error, 'description');
  return (
    <form noValidate onSubmit={submit} className="space-y-6">
      <PageHeader
        title={title}
        {...(predefined ? { description: t(`predefined.${predefined}.description`, { defaultValue: '' }) } : {})}
        actions={
          role && canManage ? (
            <>
              <Button variant="outline" asChild>
                <Link to="/admin/roles/new" search={{ from: role.id }}>
                  {t('roles.duplicate')}
                </Link>
              </Button>
              {predefined ? null : (
                <Button variant="destructive" disabled={remove.isPending} onClick={() => setConfirmDelete(true)}>
                  {t('roles.delete')}
                </Button>
              )}
            </>
          ) : null
        }
      />
      {predefined ? (
        <p className="rounded-md border border-border bg-muted px-3 py-2 text-sm text-muted-foreground">{t('roles.predefinedReadOnly')}</p>
      ) : (
        <Card aria-label={t('roles.data')} className="grid gap-4 sm:grid-cols-2">
          <Field label={t('roles.name')} error={nameError}>
            {(c) => <Input {...c} required autoComplete="off" disabled={readOnly} value={name} onChange={(e) => setName(e.target.value)} />}
          </Field>
          <Field label={t('roles.descriptionField')} error={descriptionError}>
            {(c) => (
              <Input {...c} autoComplete="off" disabled={readOnly} value={description} onChange={(e) => setDescription(e.target.value)} />
            )}
          </Field>
        </Card>
      )}

      <section aria-labelledby="role-permissions">
        <h2 id="role-permissions" className="mb-3 font-semibold">
          {t('roles.permissions')}
        </h2>
        <PermissionMatrix catalog={catalog} selected={selected} disabled={readOnly} onChange={setSelected} />
      </section>

      {predefined ? null : (
        <Card aria-labelledby="role-limits">
          <h2 id="role-limits" className="font-semibold">
            {t('roles.limits')}
          </h2>
          <p className="mt-1 mb-4 text-sm text-muted-foreground">{t('roles.limitsHelp')}</p>
          <div className="grid gap-4 sm:grid-cols-2">
            {catalog.limits.map(({ key, kind, descriptionKey }) => {
              const value = limits[key] ?? { maximum: '', currency: '' };
              const set = (change: Partial<LimitInput>) => setLimits((l) => ({ ...l, [key]: { ...value, ...change } }));
              const label = t(descriptionKey, { defaultValue: key });
              return (
                <div key={key} className="flex items-end gap-2">
                  <div className="flex-1">
                    <Field label={label}>
                      {(c) => (
                        <Input
                          {...c}
                          type="number"
                          min={0}
                          max={kind === 'percent' ? 100 : undefined}
                          step="any"
                          placeholder={t('roles.noLimit')}
                          disabled={readOnly}
                          value={value.maximum}
                          onChange={(e) => set({ maximum: e.target.value })}
                        />
                      )}
                    </Field>
                  </div>
                  {kind === 'amount' ? (
                    <div className="w-24">
                      <Input
                        aria-label={t('roles.currencyOf', { limit: label })}
                        placeholder={t('roles.currency')}
                        maxLength={3}
                        disabled={readOnly}
                        value={value.currency}
                        onChange={(e) => set({ currency: e.target.value.toUpperCase() })}
                      />
                    </div>
                  ) : null}
                </div>
              );
            })}
          </div>
        </Card>
      )}

      {save.error && !nameError && !descriptionError ? <ErrorState error={save.error} /> : null}
      {readOnly ? null : (
        <div className="flex justify-end">
          <Button type="submit" disabled={save.isPending}>
            {t('common:actions.save')}
          </Button>
        </div>
      )}
      {role ? (
        <ConfirmDialog
          open={confirmDelete}
          onOpenChange={setConfirmDelete}
          title={t('roles.deleteTitle', { name: role.name })}
          description={t('roles.deleteDescription')}
          confirmLabel={t('roles.delete')}
          destructive
          onConfirm={() =>
            remove.mutate(
              { roleId: role.id },
              {
                onSuccess: () => {
                  toast({ variant: 'success', title: t('roles.deleted', { name: role.name }) });
                  void navigate({ to: '/admin/roles' });
                },
              },
            )
          }
        />
      ) : null}
    </form>
  );
}
