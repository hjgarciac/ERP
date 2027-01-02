import { History, RotateCcw } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { permissions, useParameterHistory, useParameters, useSetParameter, type Parameter, type ParameterScope } from './api';
import { usePermissions } from '@/shared/auth/me';
import { useFormat } from '@/shared/i18n/useFormat';
import { useOrgContext } from '@/shared/layout/org';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { Button } from '@/shared/ui/button';
import { Dialog, DialogContent, DialogDescription, DialogTitle } from '@/shared/ui/dialog';
import { ErrorState } from '@/shared/ui/ErrorState';
import { Field } from '@/shared/ui/field';
import { Input, NativeSelect } from '@/shared/ui/input';
import { Card, PageHeader, Spinner } from '@/shared/ui/misc';
import { toast } from '@/shared/ui/toast-store';

const wholeTenant: ParameterScope = { companyId: null, branchId: null };

/** Parámetros de toda la organización, de una empresa o de una sucursal, agrupados por el módulo que los declara. */
export function ParametersPage() {
  const { t } = useTranslation('platform');
  const [scope, setScope] = useState(wholeTenant);
  const parameters = useParameters(scope);
  usePageTitle(t('parametersPage.title'));
  const modules = [...new Set(parameters.data?.parameters.map((p) => p.module))];
  return (
    <>
      <PageHeader title={t('parametersPage.title')} description={t('parametersPage.description')} />
      <ScopePicker scope={scope} onChange={setScope} />
      {parameters.data ? (
        <div className="max-w-3xl space-y-4">
          {modules.map((module) => (
            <Card key={module} aria-labelledby={`parameters-${module}`}>
              <h2 id={`parameters-${module}`} className="mb-4 font-semibold">
                {t(`plans.modules.${module}`, { defaultValue: module })}
              </h2>
              <div className="space-y-6">
                {parameters.data.parameters
                  .filter((p) => p.module === module)
                  .map((p) => (
                    // Al cambiar de nivel o el valor que rige, el formulario empieza de nuevo con él.
                    <ParameterForm
                      key={[scope.companyId, scope.branchId, p.key, p.valueId, p.value].join(':')}
                      parameter={p}
                      scope={scope}
                    />
                  ))}
              </div>
            </Card>
          ))}
        </div>
      ) : parameters.isError ? (
        <ErrorState error={parameters.error} onRetry={() => void parameters.refetch()} />
      ) : (
        <Spinner label={t('common:table.loading')} />
      )}
    </>
  );
}

/** Dónde se aplican los valores que se ven. Sin empresas solo existe el nivel de toda la organización. */
function ScopePicker({ scope, onChange }: { scope: ParameterScope; onChange: (scope: ParameterScope) => void }) {
  const { t } = useTranslation('platform');
  const context = useOrgContext().data;
  const companies = context?.companies.filter((c) => c.isActive) ?? [];
  const branches = context?.branches.filter((b) => b.isActive && b.companyId === scope.companyId) ?? [];
  if (companies.length === 0) return null;
  return (
    <div className="mb-4 max-w-3xl space-y-2">
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label={t('parametersPage.company')}>
          {(c) => (
            <NativeSelect {...c} value={scope.companyId ?? ''} onChange={(e) => onChange({ companyId: e.target.value || null, branchId: null })}>
              <option value="">{t('parametersPage.allCompanies')}</option>
              {companies.map((company) => (
                <option key={company.id} value={company.id}>
                  {company.legalName}
                </option>
              ))}
            </NativeSelect>
          )}
        </Field>
        {branches.length > 0 ? (
          <Field label={t('parametersPage.branch')}>
            {(c) => (
              <NativeSelect {...c} value={scope.branchId ?? ''} onChange={(e) => onChange({ ...scope, branchId: e.target.value || null })}>
                <option value="">{t('parametersPage.allBranches')}</option>
                {branches.map((branch) => (
                  <option key={branch.id} value={branch.id}>
                    {branch.name}
                  </option>
                ))}
              </NativeSelect>
            )}
          </Field>
        ) : null}
      </div>
      {scope.companyId ? <p className="text-xs text-muted-foreground">{t('parametersPage.scopeHelp')}</p> : null}
    </div>
  );
}

function useValueText(parameter: Parameter) {
  const { t } = useTranslation('platform');
  return (value: string) => {
    if (parameter.kind === 'boolean') return t(value === 'true' ? 'parametersPage.yes' : 'parametersPage.no');
    if (parameter.kind === 'choice') return t(`${parameter.nameKey}_options.${value}`, { defaultValue: value });
    return value === '' ? t('parametersPage.empty') : value;
  };
}

function ParameterForm({ parameter, scope }: { parameter: Parameter; scope: ParameterScope }) {
  const { t } = useTranslation('platform');
  const can = usePermissions();
  const save = useSetParameter(parameter, scope);
  const text = useValueText(parameter);
  const [value, setValue] = useState(parameter.value);
  const [showHistory, setShowHistory] = useState(false);
  const readOnly = !can(permissions.parametersManage);
  const disabled = readOnly || save.isPending;
  const name = t(parameter.nameKey, { defaultValue: parameter.key });
  // En una empresa o sucursal, lo que no tiene valor propio sigue al nivel superior, aunque allí cambie.
  const inherits = scope.companyId !== null && parameter.valueId === null;
  const numeric = parameter.kind === 'integer' || parameter.kind === 'decimal';
  const options = parameter.kind === 'boolean' ? ['true', 'false'] : parameter.options;
  const help = [
    t(`${parameter.nameKey}_help`, { defaultValue: '' }),
    parameter.minimum !== null && parameter.maximum !== null
      ? t('parametersPage.range', { minimum: parameter.minimum, maximum: parameter.maximum })
      : '',
    t('parametersPage.default', { value: text(parameter.defaultValue) }),
    scope.companyId === null
      ? ''
      : t(`parametersPage.sources.${inherits ? (parameter.source ?? 'default') : 'own'}`, { value: text(parameter.value) }),
  ]
    .filter(Boolean)
    .join(' ');

  const submit = (next: string | null) => {
    if (!save.isPending) save.mutate({ value: next }, { onSuccess: () => toast({ variant: 'success', title: t('saved') }) });
  };

  return (
    <form
      noValidate
      onSubmit={(event) => {
        event.preventDefault();
        submit(value);
      }}
    >
      <div className="flex flex-wrap items-start gap-2">
        <div className="min-w-60 flex-1">
          <Field label={name} help={help}>
            {(c) =>
              options.length > 0 ? (
                <NativeSelect {...c} value={value} disabled={disabled} onChange={(e) => setValue(e.target.value)}>
                  {options.map((option) => (
                    <option key={option} value={option}>
                      {text(option)}
                    </option>
                  ))}
                </NativeSelect>
              ) : (
                <Input
                  {...c}
                  type={numeric ? 'number' : 'text'}
                  step={parameter.kind === 'decimal' ? 'any' : undefined}
                  min={parameter.minimum ?? undefined}
                  max={parameter.maximum ?? undefined}
                  value={value}
                  disabled={disabled}
                  onChange={(e) => setValue(e.target.value)}
                />
              )
            }
          </Field>
        </div>
        <div className="flex gap-1 pt-6.5">
          {readOnly ? null : (
            <>
              <Button type="submit" disabled={save.isPending || (value === parameter.value && !inherits)}>
                {t('common:actions.save')}
              </Button>
              <Button
                type="button"
                variant="ghost"
                size="icon"
                disabled={save.isPending || parameter.valueId === null}
                aria-label={t(scope.companyId === null ? 'parametersPage.reset' : 'parametersPage.inherit', { name })}
                onClick={() => submit(null)}
              >
                <RotateCcw aria-hidden />
              </Button>
            </>
          )}
          <Button
            type="button"
            variant="ghost"
            size="icon"
            aria-label={t('parametersPage.history', { name })}
            onClick={() => setShowHistory(true)}
          >
            <History aria-hidden />
          </Button>
        </div>
      </div>
      {save.error ? <ErrorState className="mt-2" error={save.error} /> : null}
      <Dialog open={showHistory} onOpenChange={setShowHistory}>
        <DialogContent className="max-h-[80vh] overflow-y-auto">
          <DialogTitle>{t('parametersPage.history', { name })}</DialogTitle>
          <DialogDescription className="mt-1 mb-4">{t('parametersPage.historyDescription')}</DialogDescription>
          <ParameterHistory parameter={parameter} scope={scope} />
        </DialogContent>
      </Dialog>
    </form>
  );
}

function ParameterHistory({ parameter, scope }: { parameter: Parameter; scope: ParameterScope }) {
  const { t } = useTranslation('platform');
  const format = useFormat();
  const text = useValueText(parameter);
  const history = useParameterHistory(parameter.key, scope);
  if (history.isError) return <ErrorState error={history.error} onRetry={() => void history.refetch()} />;
  if (!history.data) return <Spinner label={t('common:table.loading')} />;
  if (history.data.changes.length === 0) return <p className="text-sm">{t('parametersPage.historyEmpty')}</p>;
  const person = (name: string | null) => name ?? t('parametersPage.unknownUser');
  return (
    <ol className="space-y-3 text-sm">
      {history.data.changes.map((change) => (
        <li key={change.validFrom}>
          <p className="font-medium">{text(change.value)}</p>
          <p className="text-xs text-muted-foreground">
            {t('parametersPage.setBy', { name: person(change.setBy), date: format.dateTime(change.validFrom) })}
          </p>
          {change.validTo ? (
            <p className="text-xs text-muted-foreground">
              {t('parametersPage.closedBy', { name: person(change.closedBy), date: format.dateTime(change.validTo) })}
            </p>
          ) : null}
        </li>
      ))}
    </ol>
  );
}
