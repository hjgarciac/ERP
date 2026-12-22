import { Pencil, Plus } from 'lucide-react';
import { useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { permissions, useCategories, useCreateUnit, useSaveCategory, useUnits, useUpdateUnit, type Category, type Unit } from './api';
import { usePermissions } from '@/shared/auth/me';
import { useFormat } from '@/shared/i18n/useFormat';
import { orNull } from '@/shared/lib/text';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { Button } from '@/shared/ui/button';
import { ErrorState } from '@/shared/ui/ErrorState';
import { CheckboxField, Field } from '@/shared/ui/field';
import { FormDialog, FormShell, TextField } from '@/shared/ui/form-dialog';
import { NativeSelect } from '@/shared/ui/input';
import { Badge, Card, PageHeader, Spinner } from '@/shared/ui/misc';
import { toast } from '@/shared/ui/toast-store';

export function UnitsPage() {
  const { t } = useTranslation('catalog');
  usePageTitle(t('uoms.title'));
  return (
    <>
      <PageHeader title={t('uoms.title')} description={t('uoms.description')} />
      <div className="grid items-start gap-6 xl:grid-cols-[2fr_1fr]">
        <Units />
        <Categories />
      </div>
    </>
  );
}

function Section({ title, description, action, children }: { title: string; description: string; action: ReactNode; children: ReactNode }) {
  return (
    <Card aria-label={title} className="overflow-x-auto">
      <div className="mb-4 flex items-start justify-between gap-2">
        <div>
          <h2 className="font-semibold">{title}</h2>
          <p className="text-sm text-muted-foreground">{description}</p>
        </div>
        {action}
      </div>
      {children}
    </Card>
  );
}

function Units() {
  const { t } = useTranslation('catalog');
  const format = useFormat();
  const canWrite = usePermissions()(permissions.productsWrite);
  const units = useUnits();
  const [editing, setEditing] = useState<Unit | 'new' | null>(null);
  const existing = editing === 'new' ? null : editing;
  if (units.isPending) return <Spinner label={t('common:table.loading')} />;
  if (units.isError && !units.data) return <ErrorState error={units.error} onRetry={() => void units.refetch()} />;
  const { items, categories } = units.data;
  // La de referencia es a la que se refieren las equivalencias de su categoría.
  const referenceOf = (category: string) => items.find((u) => u.id === null && u.category === category && u.factor && Number(u.factor) === 1);
  return (
    <Section
      title={t('uoms.units')}
      description={t('uoms.unitsDescription')}
      action={
        canWrite ? (
          <Button size="sm" onClick={() => setEditing('new')}>
            <Plus aria-hidden />
            {t('uoms.new')}
          </Button>
        ) : null
      }
    >
      <table className="w-full text-sm">
        <caption className="sr-only">{t('uoms.units')}</caption>
        <thead className="border-b border-border text-left">
          <tr>
            <th scope="col" className="py-2 pr-4 font-medium">
              {t('fields.name')}
            </th>
            <th scope="col" className="py-2 pr-4 font-medium">
              {t('uoms.code')}
            </th>
            <th scope="col" className="py-2 pr-4 font-medium">
              {t('uoms.equivalence')}
            </th>
            <th scope="col" className="py-2 pr-4 text-right font-medium">
              {t('uoms.decimals')}
            </th>
            <th scope="col" className="py-2 text-right font-medium">
              {t('uoms.origin')}
            </th>
          </tr>
        </thead>
        {categories.map((category) => (
          <tbody key={category} className="divide-y divide-border border-b border-border">
            <tr>
              <th scope="colgroup" colSpan={5} className="pt-4 pb-1 text-left text-xs font-medium text-muted-foreground uppercase">
                {t(`uoms.categories.${category}`, { defaultValue: category })}
              </th>
            </tr>
            {items
              .filter((u) => u.category === category)
              .map((unit) => (
                <tr key={unit.code}>
                  <td className="py-2 pr-4">
                    {unit.name} {unit.isActive ? null : <Badge>{t('status.inactive')}</Badge>}
                  </td>
                  <td className="py-2 pr-4 font-mono text-xs">{unit.code}</td>
                  <td className="py-2 pr-4 text-muted-foreground">
                    {unit.factor === null
                      ? t('uoms.perProduct')
                      : `${format.quantity(unit.factor, 10)} ${referenceOf(category)?.name ?? ''}`.trim()}
                  </td>
                  <td className="py-2 pr-4 text-right">{unit.decimals}</td>
                  <td className="py-2 text-right">
                    {unit.id === null ? (
                      <span className="text-muted-foreground">{t('uoms.standard')}</span>
                    ) : canWrite ? (
                      <Button variant="ghost" size="icon" aria-label={t('edit', { name: unit.name })} onClick={() => setEditing(unit)}>
                        <Pencil aria-hidden />
                      </Button>
                    ) : (
                      t('uoms.own')
                    )}
                  </td>
                </tr>
              ))}
          </tbody>
        ))}
      </table>
      <FormDialog
        open={editing !== null}
        title={existing ? t('edit', { name: existing.name }) : t('uoms.new')}
        description={t('uoms.formDescription')}
        onClose={() => setEditing(null)}
      >
        {existing ? (
          <EditUnitForm unit={existing} onDone={() => setEditing(null)} />
        ) : (
          <NewUnitForm
            categories={categories}
            referenceName={(category) => referenceOf(category)?.name ?? ''}
            onDone={() => setEditing(null)}
          />
        )}
      </FormDialog>
    </Section>
  );
}

function NewUnitForm({
  categories,
  referenceName,
  onDone,
}: {
  categories: string[];
  referenceName: (category: string) => string;
  onDone: () => void;
}) {
  const { t } = useTranslation('catalog');
  const create = useCreateUnit();
  const [form, setForm] = useState({ code: '', name: '', category: categories[0] ?? '', factor: '', decimals: '0' });
  const set = (change: Partial<typeof form>) => setForm({ ...form, ...change });
  return (
    <FormShell
      error={create.error}
      disabled={create.isPending || !form.code.trim() || !form.name.trim() || !form.decimals}
      onSubmit={() =>
        create.mutate(
          { ...form, factor: orNull(form.factor) },
          {
            onSuccess: (unit) => {
              toast({ variant: 'success', title: t('saved', { name: unit.name }) });
              onDone();
            },
          },
        )
      }
    >
      <div className="grid gap-4 sm:grid-cols-2">
        <TextField label={t('fields.name')} required maxLength={60} value={form.name} onChange={(name) => set({ name })} />
        <TextField label={t('uoms.code')} help={t('uoms.codeHelp')} required maxLength={20} value={form.code} onChange={(code) => set({ code })} />
        <Field label={t('uoms.category')}>
          {(c) => (
            <NativeSelect {...c} value={form.category} onChange={(e) => set({ category: e.target.value })}>
              {categories.map((category) => (
                <option key={category} value={category}>
                  {t(`uoms.categories.${category}`, { defaultValue: category })}
                </option>
              ))}
            </NativeSelect>
          )}
        </Field>
        <TextField
          label={t('uoms.decimals')}
          help={t('uoms.decimalsHelp')}
          type="number"
          min={0}
          required
          value={form.decimals}
          onChange={(decimals) => set({ decimals })}
        />
      </div>
      <TextField
        label={t('uoms.factor', { unit: referenceName(form.category) })}
        help={t('uoms.factorHelp')}
        type="number"
        min={0}
        step="any"
        value={form.factor}
        onChange={(factor) => set({ factor })}
      />
    </FormShell>
  );
}

function EditUnitForm({ unit, onDone }: { unit: Unit; onDone: () => void }) {
  const { t } = useTranslation('catalog');
  const update = useUpdateUnit();
  const [name, setName] = useState(unit.name);
  const [isActive, setIsActive] = useState(unit.isActive);
  return (
    <FormShell
      error={update.error}
      disabled={update.isPending || !name.trim()}
      onSubmit={() =>
        update.mutate(
          { id: unit.id ?? '', name, isActive, rowVersion: unit.rowVersion },
          {
            onSuccess: (saved) => {
              toast({ variant: 'success', title: t('saved', { name: saved.name }) });
              onDone();
            },
          },
        )
      }
    >
      <TextField label={t('fields.name')} required maxLength={60} value={name} onChange={setName} />
      <CheckboxField label={t('uoms.active')} help={t('uoms.activeHelp')} checked={isActive} onChange={setIsActive} />
    </FormShell>
  );
}

function Categories() {
  const { t } = useTranslation('catalog');
  const canWrite = usePermissions()(permissions.productsWrite);
  const categories = useCategories();
  const [editing, setEditing] = useState<Category | 'new' | null>(null);
  const existing = editing === 'new' ? null : editing;
  if (categories.isPending) return <Spinner label={t('common:table.loading')} />;
  if (categories.isError && !categories.data) return <ErrorState error={categories.error} onRetry={() => void categories.refetch()} />;
  return (
    <Section
      title={t('categories.title')}
      description={t('categories.description')}
      action={
        canWrite ? (
          <Button size="sm" onClick={() => setEditing('new')}>
            <Plus aria-hidden />
            {t('categories.new')}
          </Button>
        ) : null
      }
    >
      {categories.data.length === 0 ? (
        <p className="text-sm text-muted-foreground">{t('categories.empty')}</p>
      ) : (
        <ul aria-label={t('categories.title')} className="divide-y divide-border">
          {categories.data.map((category) => (
            <li key={category.id} className="flex items-center justify-between gap-2 py-2 text-sm">
              <span>
                {category.name} {category.isActive ? null : <Badge>{t('status.inactive')}</Badge>}
              </span>
              {canWrite ? (
                <Button variant="ghost" size="icon" aria-label={t('edit', { name: category.name })} onClick={() => setEditing(category)}>
                  <Pencil aria-hidden />
                </Button>
              ) : null}
            </li>
          ))}
        </ul>
      )}
      <FormDialog
        open={editing !== null}
        title={existing ? t('edit', { name: existing.name }) : t('categories.new')}
        description={t('categories.formDescription')}
        onClose={() => setEditing(null)}
      >
        <CategoryForm existing={existing} onDone={() => setEditing(null)} />
      </FormDialog>
    </Section>
  );
}

function CategoryForm({ existing, onDone }: { existing: Category | null; onDone: () => void }) {
  const { t } = useTranslation('catalog');
  const save = useSaveCategory();
  const [name, setName] = useState(existing?.name ?? '');
  const [isActive, setIsActive] = useState(existing?.isActive ?? true);
  return (
    <FormShell
      error={save.error}
      disabled={save.isPending || !name.trim()}
      onSubmit={() =>
        save.mutate(
          { id: existing?.id ?? null, name, isActive, rowVersion: existing?.rowVersion ?? null },
          {
            onSuccess: (category) => {
              toast({ variant: 'success', title: t('saved', { name: category.name }) });
              onDone();
            },
          },
        )
      }
    >
      <TextField label={t('fields.name')} required maxLength={100} value={name} onChange={setName} />
      <CheckboxField label={t('categories.active')} help={t('categories.activeHelp')} checked={isActive} onChange={setIsActive} />
    </FormShell>
  );
}
