import { useEffect, useRef } from 'react';
import { useTranslation } from 'react-i18next';
import type { AccessCatalog } from './rolesApi';
import { Badge } from '@/shared/ui/misc';

type Permission = AccessCatalog['permissions'][number];

/** `modulo.recurso.accion`. */
const part = (permission: Permission, index: 1 | 2) => permission.name.split('.')[index] ?? '';
const unique = (values: string[]) => [...new Set(values)];

/** Primero consultar; lo demás, en el orden en que aparece. */
const readFirst = (a: string, b: string) => Number(b === 'read') - Number(a === 'read');

/** Matriz de permisos: una tabla por módulo, con los recursos en las filas y las acciones en las columnas. */
export function PermissionMatrix({
  catalog,
  selected,
  disabled,
  onChange,
}: {
  catalog: AccessCatalog;
  selected: ReadonlySet<string>;
  disabled: boolean;
  onChange: (selected: ReadonlySet<string>) => void;
}) {
  const set = (names: string[], checked: boolean) => {
    const next = new Set(selected);
    for (const name of names) {
      if (checked) next.add(name);
      else next.delete(name);
    }
    onChange(next);
  };

  return (
    <div className="space-y-4">
      {unique(catalog.permissions.map((p) => p.module)).map((module) => (
        <ModuleTable
          key={module}
          module={module}
          permissions={catalog.permissions.filter((p) => p.module === module)}
          selected={selected}
          disabled={disabled}
          onSet={set}
        />
      ))}
    </div>
  );
}

function ModuleTable({
  module,
  permissions,
  selected,
  disabled,
  onSet,
}: {
  module: string;
  permissions: Permission[];
  selected: ReadonlySet<string>;
  disabled: boolean;
  onSet: (names: string[], checked: boolean) => void;
}) {
  const { t } = useTranslation('access');
  const title = t(`modules.${module}`, { defaultValue: module });
  const actions = unique(permissions.map((p) => part(p, 2))).sort(readFirst);
  const resources = unique(permissions.map((p) => part(p, 1)));
  const count = permissions.filter((p) => selected.has(p.name)).length;

  return (
    <div className="overflow-x-auto rounded-lg border border-border">
      <table className="w-full border-collapse text-sm">
        <caption className="px-3 py-2 text-left">
          <span className="flex flex-wrap items-center gap-2">
            <ModuleCheckbox
              label={t('matrix.all', { module: title })}
              state={count === 0 ? 'none' : count === permissions.length ? 'all' : 'some'}
              disabled={disabled}
              onChange={(checked) => onSet(permissions.map((p) => p.name), checked)}
            />
            <span className="font-medium">{title}</span>
            <span className="text-xs text-muted-foreground">{t('matrix.count', { selected: count, total: permissions.length })}</span>
            {permissions.every((p) => p.includedInPlan) ? null : <Badge className="text-muted-foreground">{t('matrix.notInPlan')}</Badge>}
            {permissions.every((p) => p.administersTenant) ? (
              <span className="text-xs text-muted-foreground">{t('matrix.wholeTenant')}</span>
            ) : null}
          </span>
        </caption>
        <thead className="bg-muted/60 text-muted-foreground">
          <tr>
            <th scope="col" className="h-9 px-3 text-left font-medium">
              {t('matrix.resource')}
            </th>
            {actions.map((action) => (
              <th key={action} scope="col" className="h-9 w-28 px-3 text-center font-medium">
                {t(`actions.${action}`, { defaultValue: action })}
              </th>
            ))}
          </tr>
        </thead>
        <tbody>
          {resources.map((resource) => (
            <tr key={resource} className="border-t border-border">
              <th scope="row" className="h-10 px-3 text-left font-normal">
                {t(`resources.${module}.${resource}`, { defaultValue: resource })}
              </th>
              {actions.map((action) => {
                const permission = permissions.find((p) => part(p, 1) === resource && part(p, 2) === action);
                if (!permission) return <td key={action} />;
                const description = t(permission.descriptionKey, { defaultValue: permission.name });
                return (
                  <td key={action} className="px-3 text-center">
                    <input
                      type="checkbox"
                      className="size-4 align-middle"
                      aria-label={description}
                      title={description}
                      checked={selected.has(permission.name)}
                      disabled={disabled}
                      onChange={(e) => onSet([permission.name], e.target.checked)}
                    />
                  </td>
                );
              })}
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

function ModuleCheckbox({
  label,
  state,
  disabled,
  onChange,
}: {
  label: string;
  state: 'none' | 'some' | 'all';
  disabled: boolean;
  onChange: (checked: boolean) => void;
}) {
  const ref = useRef<HTMLInputElement>(null);
  useEffect(() => {
    // Solo existe como propiedad del DOM.
    if (ref.current) ref.current.indeterminate = state === 'some';
  }, [state]);
  return (
    <input
      ref={ref}
      type="checkbox"
      className="size-4"
      aria-label={label}
      checked={state === 'all'}
      disabled={disabled}
      onChange={(e) => onChange(e.target.checked)}
    />
  );
}
