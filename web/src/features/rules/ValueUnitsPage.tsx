import { Link } from '@tanstack/react-router';
import { ArrowLeft, Pencil, Plus, Trash2 } from 'lucide-react';
import { useMemo, useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { fetchUnits, permissions, unitListKey, useRemoveUnit, useSaveUnit, type ValueUnit } from './api';
import { fieldErrorMessage } from '@/shared/api/queryClient';
import { usePermissions } from '@/shared/auth/me';
import { useFormat } from '@/shared/i18n/useFormat';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { Button } from '@/shared/ui/button';
import { ConfirmDialog } from '@/shared/ui/confirm-dialog';
import { DataTable } from '@/shared/ui/data-table/DataTable';
import type { DataTableColumn } from '@/shared/ui/data-table/types';
import { Dialog, DialogClose, DialogContent, DialogDescription, DialogTitle } from '@/shared/ui/dialog';
import { ErrorState } from '@/shared/ui/ErrorState';
import { Field } from '@/shared/ui/field';
import { Input } from '@/shared/ui/input';
import { PageHeader } from '@/shared/ui/misc';
import { toast } from '@/shared/ui/toast-store';

const VALUE_DECIMALS = 8;

/** Unidades con las que se expresan umbrales en las condiciones, y su valor en cada periodo. */
export function ValueUnitsPage() {
  const { t } = useTranslation('rules');
  const format = useFormat();
  const can = usePermissions();
  const remove = useRemoveUnit();
  const [editing, setEditing] = useState<ValueUnit | 'new' | null>(null);
  const [removing, setRemoving] = useState<ValueUnit | null>(null);
  const canManage = can(permissions.manage);
  usePageTitle(t('units.title'));

  const columns = useMemo<DataTableColumn<ValueUnit>[]>(() => {
    const label = (unit: ValueUnit) => ({ code: unit.code, from: format.date(unit.validFrom) });
    const data: DataTableColumn<ValueUnit>[] = [
      { id: 'code', header: t('units.code'), cell: (u) => u.code, csv: (u) => u.code },
      { id: 'from', header: t('units.from'), cell: (u) => format.date(u.validFrom), csv: (u) => u.validFrom },
      { id: 'to', header: t('units.to'), cell: (u) => (u.validTo ? format.date(u.validTo) : t('units.noEnd')), csv: (u) => u.validTo },
      {
        id: 'value',
        header: t('units.value'),
        align: 'end',
        cell: (u) => format.quantity(u.value, VALUE_DECIMALS),
        csv: (u) => String(u.value),
      },
    ];
    if (!canManage) return data;
    return [
      ...data,
      {
        id: 'actions',
        header: t('units.actions'),
        align: 'end',
        cell: (u) => (
          <div className="flex justify-end gap-1">
            <Button variant="ghost" size="icon" aria-label={t('units.edit', label(u))} onClick={() => setEditing(u)}>
              <Pencil aria-hidden />
            </Button>
            <Button variant="ghost" size="icon" aria-label={t('units.remove', label(u))} onClick={() => setRemoving(u)}>
              <Trash2 aria-hidden />
            </Button>
          </div>
        ),
      },
    ];
  }, [t, format, canManage]);

  return (
    <>
      <Link to="/admin/rules" className="mb-4 inline-flex items-center gap-1 text-sm text-muted-foreground hover:text-foreground">
        <ArrowLeft className="size-4" aria-hidden />
        {t('sets.back')}
      </Link>
      <PageHeader
        title={t('units.title')}
        description={t('units.description')}
        actions={
          canManage ? (
            <Button onClick={() => setEditing('new')}>
              <Plus aria-hidden />
              {t('units.new')}
            </Button>
          ) : null
        }
      />
      <DataTable
        caption={t('units.title')}
        columns={columns}
        queryKey={[...unitListKey, 'list']}
        fetchPage={fetchUnits}
        getRowId={(u) => u.id}
        exportFileName={t('units.exportFileName')}
      />
      <Dialog open={editing !== null} onOpenChange={() => setEditing(null)}>
        <DialogContent>
          <DialogTitle>{editing === 'new' ? t('units.new') : t('units.editTitle')}</DialogTitle>
          <DialogDescription className="mt-1 mb-4">{t('units.formDescription')}</DialogDescription>
          {editing === null ? null : <UnitForm existing={editing === 'new' ? null : editing} onDone={() => setEditing(null)} />}
        </DialogContent>
      </Dialog>
      <ConfirmDialog
        open={removing !== null}
        onOpenChange={() => setRemoving(null)}
        title={t('units.removeTitle', { code: removing?.code ?? '' })}
        description={t('units.removeDescription')}
        confirmLabel={t('units.removeConfirm')}
        destructive
        onConfirm={() => {
          if (removing) remove.mutate(removing, { onSuccess: () => toast({ variant: 'success', title: t('units.removed') }) });
        }}
      />
    </>
  );
}

function UnitForm({ existing, onDone }: { existing: ValueUnit | null; onDone: () => void }) {
  const { t } = useTranslation('rules');
  const save = useSaveUnit(existing);
  const [form, setForm] = useState({
    code: existing?.code ?? '',
    validFrom: existing?.validFrom ?? '',
    validTo: existing?.validTo ?? '',
    value: existing ? String(existing.value).replace(/(\.\d*?)0+$/, '$1').replace(/\.$/, '') : '',
  });
  const submit = (event: FormEvent) => {
    event.preventDefault();
    if (save.isPending) return;
    save.mutate(
      { code: form.code.trim(), validFrom: form.validFrom || null, validTo: form.validTo || null, value: form.value || null },
      {
        onSuccess: () => {
          toast({ variant: 'success', title: t('units.saved') });
          onDone();
        },
      },
    );
  };
  const hasFieldErrors = Object.keys(save.error?.fieldErrors ?? {}).length > 0;
  return (
    <form noValidate onSubmit={submit} className="space-y-4">
      {save.error && !hasFieldErrors ? <ErrorState error={save.error} /> : null}
      <Field label={t('units.code')} help={t('units.codeHelp')} error={fieldErrorMessage(save.error, 'code')}>
        {(c) => (
          <Input
            {...c}
            required
            autoComplete="off"
            disabled={existing !== null}
            value={form.code}
            onChange={(e) => setForm({ ...form, code: e.target.value })}
          />
        )}
      </Field>
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label={t('units.from')} error={fieldErrorMessage(save.error, 'validFrom')}>
          {(c) => <Input {...c} type="date" required value={form.validFrom} onChange={(e) => setForm({ ...form, validFrom: e.target.value })} />}
        </Field>
        <Field label={t('units.to')} help={t('units.toHelp')}>
          {(c) => <Input {...c} type="date" value={form.validTo} onChange={(e) => setForm({ ...form, validTo: e.target.value })} />}
        </Field>
      </div>
      <Field label={t('units.value')} error={fieldErrorMessage(save.error, 'value')}>
        {(c) => <Input {...c} type="number" min={0} step="any" required value={form.value} onChange={(e) => setForm({ ...form, value: e.target.value })} />}
      </Field>
      <div className="flex justify-end gap-2 pt-2">
        <DialogClose asChild>
          <Button variant="outline">{t('common:actions.cancel')}</Button>
        </DialogClose>
        <Button type="submit" disabled={save.isPending}>
          {t('common:actions.save')}
        </Button>
      </div>
    </form>
  );
}
