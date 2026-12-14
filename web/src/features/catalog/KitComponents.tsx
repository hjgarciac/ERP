import { Link } from '@tanstack/react-router';
import { Pencil, Plus, Trash2 } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import {
  fetchProducts,
  permissions,
  productsKey,
  useProduct,
  useRemoveComponent,
  useSaveComponent,
  useUnitName,
  type KitComponent,
} from './api';
import { SearchSelect, type Choice } from '@/shared/ui/search-select';
import { usePermissions } from '@/shared/auth/me';
import { useFormat } from '@/shared/i18n/useFormat';
import { plainDecimal } from '@/shared/lib/text';
import { Button } from '@/shared/ui/button';
import { ConfirmDialog } from '@/shared/ui/confirm-dialog';
import type { DataTableQuery } from '@/shared/ui/data-table/types';
import { Field } from '@/shared/ui/field';
import { FormDialog, FormShell, TextField } from '@/shared/ui/form-dialog';
import { NativeSelect } from '@/shared/ui/input';
import { Card } from '@/shared/ui/misc';
import { toast } from '@/shared/ui/toast-store';

export function KitComponents({ productId, components }: { productId: string; components: KitComponent[] }) {
  const { t } = useTranslation('catalog');
  const canWrite = usePermissions()(permissions.productsWrite);
  const format = useFormat();
  const unitName = useUnitName();
  const remove = useRemoveComponent(productId);
  const [editing, setEditing] = useState<KitComponent | 'new' | null>(null);
  const [removing, setRemoving] = useState<KitComponent | null>(null);
  const existing = editing === 'new' ? null : editing;
  return (
    <>
      <p className="mb-4 text-sm text-muted-foreground">{t('kit.description')}</p>
      {canWrite ? (
        <Button className="mb-4" onClick={() => setEditing('new')}>
          <Plus aria-hidden />
          {t('kit.add')}
        </Button>
      ) : null}
      {components.length === 0 ? (
        <p className="text-sm text-muted-foreground">{t('kit.empty')}</p>
      ) : (
        <Card className="py-2">
          <ul aria-label={t('tabs.components')} className="divide-y divide-border">
            {components.map((component) => (
              <li key={component.componentId} className="flex items-center justify-between gap-2 py-2 text-sm">
                <span>
                  {format.quantity(component.quantity)} {unitName(component.unit)} ·{' '}
                  <Link
                    to="/catalog/products/$productId"
                    params={{ productId: component.componentId }}
                    className="font-medium text-primary hover:underline"
                  >
                    {component.name}
                  </Link>{' '}
                  <span className="font-mono text-xs text-muted-foreground">{component.sku}</span>
                </span>
                {canWrite ? (
                  <span className="flex gap-1">
                    <Button variant="ghost" size="icon" aria-label={t('edit', { name: component.name })} onClick={() => setEditing(component)}>
                      <Pencil aria-hidden />
                    </Button>
                    <Button variant="ghost" size="icon" aria-label={t('remove', { name: component.name })} onClick={() => setRemoving(component)}>
                      <Trash2 aria-hidden />
                    </Button>
                  </span>
                ) : null}
              </li>
            ))}
          </ul>
        </Card>
      )}
      <FormDialog
        open={editing !== null}
        title={existing ? t('edit', { name: existing.name }) : t('kit.add')}
        description={t('kit.formDescription')}
        onClose={() => setEditing(null)}
      >
        <ComponentForm productId={productId} existing={existing} onDone={() => setEditing(null)} />
      </FormDialog>
      <ConfirmDialog
        open={removing !== null}
        onOpenChange={() => setRemoving(null)}
        title={t('kit.removeTitle', { name: removing?.name })}
        description={t('kit.removeDescription')}
        confirmLabel={t('removeAction')}
        destructive
        onConfirm={() => {
          if (removing) remove.mutate({ id: removing.componentId }, { onSuccess: () => toast({ variant: 'success', title: t('kit.removed') }) });
        }}
      />
    </>
  );
}

/** Lo que puede ir en un kit: ni otro kit ni algo inactivo. Que no tenga variantes lo comprueba la Api. */
async function fetchCandidates(query: DataTableQuery, signal: AbortSignal) {
  const page = await fetchProducts({ ...query, filters: { ...query.filters, status: 'active' } }, signal);
  return { ...page, items: page.items.filter((p) => p.type !== 'kit').map((p) => ({ id: p.id, label: `${p.sku} · ${p.name}` })) };
}

function ComponentForm({ productId, existing, onDone }: { productId: string; existing: KitComponent | null; onDone: () => void }) {
  const { t } = useTranslation('catalog');
  const unitName = useUnitName();
  const save = useSaveComponent(productId);
  const [component, setComponent] = useState<Choice | null>(
    existing ? { id: existing.componentId, label: `${existing.sku} · ${existing.name}` } : null,
  );
  const [quantity, setQuantity] = useState(existing ? plainDecimal(existing.quantity) : '1');
  const [chosenUnit, setUnit] = useState(existing?.unit ?? '');
  const detail = useProduct(component?.id ?? null).data;
  const units = detail ? [detail.product.baseUnit, ...detail.units.filter((u) => u.isActive || u.unit === existing?.unit).map((u) => u.unit)] : [];
  const unit = units.includes(chosenUnit) ? chosenUnit : (units[0] ?? '');
  return (
    <FormShell
      error={save.error}
      disabled={save.isPending || !component || !unit || !quantity}
      onSubmit={() => {
        if (!component) return;
        save.mutate(
          { componentId: component.id, quantity, unit, rowVersion: existing?.rowVersion ?? null },
          {
            onSuccess: (saved) => {
              toast({ variant: 'success', title: t('saved', { name: saved.name }) });
              onDone();
            },
          },
        );
      }}
    >
      {existing ? null : (
        <SearchSelect
          label={t('product')}
          searchLabel={t('searchProduct')}
          emptyOption={t('choose')}
          queryKey={[...productsKey, 'components']}
          fetchPage={fetchCandidates}
          value={component}
          onChange={setComponent}
        />
      )}
      <div className="grid gap-4 sm:grid-cols-2">
        <TextField label={t('fields.quantity')} type="number" min={0} step="any" required value={quantity} onChange={setQuantity} />
        <Field label={t('units.unit')}>
          {(c) => (
            <NativeSelect {...c} disabled={units.length === 0} value={unit} onChange={(e) => setUnit(e.target.value)}>
              {units.map((value) => (
                <option key={value} value={value}>
                  {unitName(value)}
                </option>
              ))}
            </NativeSelect>
          )}
        </Field>
      </div>
    </FormShell>
  );
}
