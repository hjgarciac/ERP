import { Pencil, Plus } from 'lucide-react';
import { useCallback, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { fetchRegisters, registersKey, useSaveRegister, type CashRegister } from './cash';
import { useActiveOrg, useOrgReady } from '@/shared/layout/org';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { Button } from '@/shared/ui/button';
import { DataTable } from '@/shared/ui/data-table/DataTable';
import type { DataTableColumn, DataTableQuery } from '@/shared/ui/data-table/types';
import { CheckboxField } from '@/shared/ui/field';
import { FormDialog, FormShell, TextField } from '@/shared/ui/form-dialog';
import { Badge, PageHeader } from '@/shared/ui/misc';
import { toast } from '@/shared/ui/toast-store';

/** Las cajas de la sucursal: cada cajero abre su turno en una. */
export function CashRegistersPage() {
  const { t } = useTranslation('receivables');
  usePageTitle(t('cash.registers.title'));
  const branch = useActiveOrg()?.branch;
  const branchId = branch?.id;
  const orgReady = useOrgReady();
  const [editing, setEditing] = useState<CashRegister | 'new' | null>(null);
  const fetchPage = useCallback((query: DataTableQuery, signal: AbortSignal) => fetchRegisters(branchId, query, signal), [branchId]);
  const columns = useMemo<DataTableColumn<CashRegister>[]>(() => {
    const status = (r: CashRegister) => t(r.isActive ? 'cash.registers.active' : 'cash.registers.inactive');
    return [
      { id: 'code', header: t('cash.registers.code'), cell: (r) => r.code, csv: (r) => r.code },
      { id: 'name', header: t('cash.registers.name'), cell: (r) => r.name, csv: (r) => r.name },
      {
        id: 'status',
        header: t('cash.statusLabel'),
        cell: (r) => (
          <div className="flex flex-wrap gap-1">
            <Badge>{status(r)}</Badge>
            {r.inUse ? <Badge className="border-primary text-primary">{t('cash.inUse')}</Badge> : null}
          </div>
        ),
        csv: status,
      },
      {
        id: 'actions',
        header: t('cash.registers.actions'),
        align: 'end',
        cell: (r) => (
          <Button variant="ghost" size="icon" aria-label={t('cash.registers.edit', { name: r.name })} onClick={() => setEditing(r)}>
            <Pencil aria-hidden />
          </Button>
        ),
      },
    ];
  }, [t]);

  return (
    <>
      <PageHeader
        title={t('cash.registers.title')}
        description={t('cash.registers.description')}
        actions={
          branch ? (
            <Button onClick={() => setEditing('new')}>
              <Plus aria-hidden />
              {t('cash.registers.new')}
            </Button>
          ) : undefined
        }
      />
      <DataTable
        key={branchId ?? ''}
        waiting={!orgReady}
        caption={t('cash.registers.title')}
        columns={columns}
        queryKey={[...registersKey, branchId ?? null]}
        fetchPage={fetchPage}
        getRowId={(r) => r.id}
        searchable={false}
        exportFileName={t('cash.registers.exportFileName')}
      />
      <FormDialog
        open={editing !== null}
        title={editing && editing !== 'new' ? t('cash.registers.edit', { name: editing.name }) : t('cash.registers.new')}
        description={t('cash.registers.formDescription', { branch: branch?.name ?? '' })}
        onClose={() => setEditing(null)}
      >
        <RegisterForm existing={editing === 'new' ? null : editing} branchId={branchId ?? ''} onDone={() => setEditing(null)} />
      </FormDialog>
    </>
  );
}

function RegisterForm({ existing, branchId, onDone }: { existing: CashRegister | null; branchId: string; onDone: () => void }) {
  const { t } = useTranslation('receivables');
  const save = useSaveRegister();
  const [form, setForm] = useState({ code: existing?.code ?? '', name: existing?.name ?? '', isActive: existing?.isActive ?? true });
  const set = (change: Partial<typeof form>) => setForm({ ...form, ...change });
  return (
    <FormShell
      error={save.error}
      disabled={save.isPending || !form.code.trim() || !form.name.trim()}
      onSubmit={() =>
        save.mutate(
          { id: existing?.id ?? null, branchId, code: form.code.trim(), name: form.name.trim(), isActive: form.isActive, rowVersion: existing?.rowVersion ?? null },
          {
            onSuccess: (saved) => {
              toast({ variant: 'success', title: t('cash.registers.saved', { name: saved.name }) });
              onDone();
            },
          },
        )
      }
    >
      <div className="grid gap-4 sm:grid-cols-[1fr_2fr]">
        <TextField label={t('cash.registers.code')} required maxLength={20} value={form.code} onChange={(code) => set({ code })} />
        <TextField label={t('cash.registers.name')} required maxLength={100} value={form.name} onChange={(name) => set({ name })} />
      </div>
      <CheckboxField
        label={t('cash.registers.active')}
        help={t('cash.registers.activeHelp')}
        checked={form.isActive}
        disabled={existing?.inUse ?? false}
        onChange={(isActive) => set({ isActive })}
      />
    </FormShell>
  );
}
