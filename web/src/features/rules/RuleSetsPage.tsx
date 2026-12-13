import { Link, useNavigate } from '@tanstack/react-router';
import { Plus } from 'lucide-react';
import { useMemo, useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { fetchRuleSets, permissions, setListKey, useCreateRuleSet, useDefinitions, type RuleSetSummary } from './api';
import { fieldErrorMessage } from '@/shared/api/queryClient';
import { usePermissions } from '@/shared/auth/me';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { Button } from '@/shared/ui/button';
import { DataTable } from '@/shared/ui/data-table/DataTable';
import type { DataTableColumn } from '@/shared/ui/data-table/types';
import { Dialog, DialogClose, DialogContent, DialogDescription, DialogTitle } from '@/shared/ui/dialog';
import { ErrorState } from '@/shared/ui/ErrorState';
import { Field } from '@/shared/ui/field';
import { Input, NativeSelect } from '@/shared/ui/input';
import { PageHeader, Spinner } from '@/shared/ui/misc';

export function RuleSetsPage() {
  const { t } = useTranslation('rules');
  const can = usePermissions();
  const [creating, setCreating] = useState(false);
  usePageTitle(t('sets.title'));

  const columns = useMemo<DataTableColumn<RuleSetSummary>[]>(() => {
    const type = (set: RuleSetSummary) => t(`definitions.${set.definitionKey}.name`, { defaultValue: set.definitionKey });
    return [
      {
        id: 'name',
        header: t('sets.name'),
        cell: (set) => (
          <Link to="/admin/rules/$versionId" params={{ versionId: set.latestVersionId }} className="font-medium text-primary hover:underline">
            {set.name}
          </Link>
        ),
        csv: (set) => set.name,
      },
      { id: 'code', header: t('sets.code'), cell: (set) => set.code, csv: (set) => set.code },
      { id: 'type', header: t('sets.type'), cell: type, csv: type },
      {
        id: 'published',
        header: t('sets.published'),
        cell: (set) => (set.publishedVersion === null ? '—' : t('version.number', { version: set.publishedVersion })),
        csv: (set) => (set.publishedVersion === null ? null : Number(set.publishedVersion)),
      },
      {
        id: 'draft',
        header: t('sets.draft'),
        cell: (set) => (set.draftVersion === null ? '—' : t('version.number', { version: set.draftVersion })),
        csv: (set) => (set.draftVersion === null ? null : Number(set.draftVersion)),
      },
    ];
  }, [t]);

  return (
    <>
      <PageHeader
        title={t('sets.title')}
        description={t('sets.description')}
        actions={
          <>
            <Button variant="outline" asChild>
              <Link to="/admin/rules/units">{t('units.title')}</Link>
            </Button>
            {can(permissions.manage) ? (
              <Button onClick={() => setCreating(true)}>
                <Plus aria-hidden />
                {t('sets.new')}
              </Button>
            ) : null}
          </>
        }
      />
      <DataTable
        caption={t('sets.title')}
        columns={columns}
        queryKey={setListKey}
        fetchPage={fetchRuleSets}
        getRowId={(set) => set.latestVersionId}
        exportFileName={t('sets.exportFileName')}
      />
      <Dialog open={creating} onOpenChange={setCreating}>
        <DialogContent>
          <DialogTitle>{t('sets.new')}</DialogTitle>
          <DialogDescription className="mt-1 mb-4">{t('sets.newDescription')}</DialogDescription>
          <CreateForm />
        </DialogContent>
      </Dialog>
    </>
  );
}

function CreateForm() {
  const { t } = useTranslation('rules');
  const navigate = useNavigate();
  const definitions = useDefinitions();
  const create = useCreateRuleSet();
  const [form, setForm] = useState({ name: '', code: '', definitionKey: '' });
  if (definitions.isError) return <ErrorState error={definitions.error} onRetry={() => void definitions.refetch()} />;
  if (!definitions.data) return <Spinner label={t('common:table.loading')} />;
  if (definitions.data.length === 0) return <p className="text-sm">{t('sets.noDefinitions')}</p>;

  const definitionKey = form.definitionKey || (definitions.data[0]?.key ?? '');
  const submit = (event: FormEvent) => {
    event.preventDefault();
    if (create.isPending) return;
    create.mutate(
      { ...form, code: form.code.trim(), definitionKey },
      { onSuccess: (set) => void navigate({ to: '/admin/rules/$versionId', params: { versionId: set.id } }) },
    );
  };
  const nameError = fieldErrorMessage(create.error, 'name');
  const codeError =
    fieldErrorMessage(create.error, 'code') ??
    (create.error && ['rules.rule_set.code_invalid', 'rules.rule_set.already_exists'].includes(create.error.code)
      ? t(`errors:${create.error.code}`)
      : undefined);
  return (
    <form noValidate onSubmit={submit} className="space-y-4">
      {create.error && !nameError && !codeError ? <ErrorState error={create.error} /> : null}
      <Field label={t('sets.type')} help={t('sets.typeHelp')}>
        {(c) => (
          <NativeSelect {...c} value={definitionKey} onChange={(e) => setForm({ ...form, definitionKey: e.target.value })}>
            {definitions.data.map(({ key }) => (
              <option key={key} value={key}>
                {t(`definitions.${key}.name`, { defaultValue: key })}
              </option>
            ))}
          </NativeSelect>
        )}
      </Field>
      <Field label={t('sets.name')} error={nameError}>
        {(c) => <Input {...c} required maxLength={200} autoComplete="off" value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} />}
      </Field>
      <Field label={t('sets.code')} help={t('sets.codeHelp')} error={codeError}>
        {(c) => <Input {...c} required maxLength={100} autoComplete="off" value={form.code} onChange={(e) => setForm({ ...form, code: e.target.value })} />}
      </Field>
      <div className="flex justify-end gap-2 pt-2">
        <DialogClose asChild>
          <Button variant="outline">{t('common:actions.cancel')}</Button>
        </DialogClose>
        <Button type="submit" disabled={create.isPending}>
          {t('sets.create')}
        </Button>
      </div>
    </form>
  );
}
