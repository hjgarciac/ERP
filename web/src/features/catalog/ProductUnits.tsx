import { Link } from '@tanstack/react-router';
import { Pencil, Plus, Trash2 } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import {
  permissions,
  useAddBarcode,
  useRemoveBarcode,
  useSaveProductUnit,
  useUnitName,
  useUnits,
  type Barcode,
  type ProductDetail,
  type ProductUnit,
} from './api';
import { usePermissions } from '@/shared/auth/me';
import { useFormat } from '@/shared/i18n/useFormat';
import { orNull, plainDecimal } from '@/shared/lib/text';
import { Button } from '@/shared/ui/button';
import { ConfirmDialog } from '@/shared/ui/confirm-dialog';
import { CheckboxField, Field } from '@/shared/ui/field';
import { FormDialog, FormShell, TextField } from '@/shared/ui/form-dialog';
import { NativeSelect } from '@/shared/ui/input';
import { Badge, Card } from '@/shared/ui/misc';
import { toast } from '@/shared/ui/toast-store';

const uses = ['forPurchase', 'forSale', 'forStock'] as const;

export function ProductUnits({ detail }: { detail: ProductDetail }) {
  const { t } = useTranslation('catalog');
  const { product, parent, units } = detail;
  const canWrite = usePermissions()(permissions.productsWrite);
  const format = useFormat();
  const unitName = useUnitName();
  const [editing, setEditing] = useState<ProductUnit | 'new' | null>(null);
  const existing = editing === 'new' ? null : editing;
  const base = unitName(product.baseUnit);
  return (
    <div className="grid items-start gap-4 lg:grid-cols-2">
      <Card aria-label={t('units.title')}>
        <div className="mb-3 flex items-start justify-between gap-2">
          <div>
            <h2 className="font-semibold">{t('units.title')}</h2>
            <p className="text-sm text-muted-foreground">{t('units.base', { unit: base })}</p>
          </div>
          {canWrite && !parent ? (
            <Button variant="outline" size="sm" onClick={() => setEditing('new')}>
              <Plus aria-hidden />
              {t('units.add')}
            </Button>
          ) : null}
        </div>
        {parent ? (
          <p className="mb-3 text-sm text-muted-foreground">
            {t('units.inherited')}{' '}
            <Link
              to="/catalog/products/$productId"
              params={{ productId: parent.id }}
              search={{ tab: 'units' }}
              className="text-primary hover:underline"
            >
              {parent.name}
            </Link>
          </p>
        ) : null}
        {units.length === 0 ? (
          <p className="text-sm text-muted-foreground">{t('units.empty')}</p>
        ) : (
          <ul aria-label={t('units.title')} className="divide-y divide-border">
            {units.map((unit) => (
              <li key={unit.unit} className="flex items-center justify-between gap-2 py-2 text-sm">
                <div>
                  <p className="flex flex-wrap items-center gap-2 font-medium">
                    {t('units.equivalence', { unit: unitName(unit.unit), factor: format.quantity(unit.factor, 10), base })}
                    {unit.isActive ? null : <Badge>{t('status.inactive')}</Badge>}
                  </p>
                  <p className="text-muted-foreground">
                    {uses
                      .filter((use) => unit[use])
                      .map((use) => t(`units.${use}`))
                      .join(', ')}
                  </p>
                </div>
                {canWrite && !parent ? (
                  <Button variant="ghost" size="icon" aria-label={t('edit', { name: unitName(unit.unit) })} onClick={() => setEditing(unit)}>
                    <Pencil aria-hidden />
                  </Button>
                ) : null}
              </li>
            ))}
          </ul>
        )}
      </Card>
      <Barcodes detail={detail} />
      <FormDialog
        open={editing !== null}
        title={existing ? t('edit', { name: unitName(existing.unit) }) : t('units.add')}
        description={t('units.formDescription', { unit: base })}
        onClose={() => setEditing(null)}
      >
        <UnitForm detail={detail} existing={existing} onDone={() => setEditing(null)} />
      </FormDialog>
    </div>
  );
}

function UnitForm({
  detail: { product, units: own },
  existing,
  onDone,
}: {
  detail: ProductDetail;
  existing: ProductUnit | null;
  onDone: () => void;
}) {
  const { t } = useTranslation('catalog');
  const save = useSaveProductUnit(product.id);
  const units = useUnits().data?.items ?? [];
  const unitName = useUnitName();
  const [form, setForm] = useState({
    unit: existing?.unit ?? '',
    factor: existing ? plainDecimal(existing.factor) : '',
    forPurchase: existing?.forPurchase ?? true,
    forSale: existing?.forSale ?? true,
    forStock: existing?.forStock ?? false,
    isActive: existing?.isActive ?? true,
  });
  const set = (change: Partial<typeof form>) => setForm({ ...form, ...change });

  const base = units.find((u) => u.code === product.baseUnit);
  const unit = units.find((u) => u.code === form.unit);
  // Doce por docena es siempre doce: la Api pone la equivalencia entre las de una misma categoría.
  const isFixed = Boolean(unit?.factor && base?.factor && unit.category === base.category);
  const offered = units.filter((u) => u.isActive && u.code !== product.baseUnit && own.every((o) => o.unit !== u.code));
  return (
    <FormShell
      error={save.error}
      disabled={save.isPending || !form.unit || (!isFixed && !form.factor)}
      onSubmit={() =>
        save.mutate(
          { ...form, factor: isFixed ? null : orNull(form.factor), rowVersion: existing?.rowVersion ?? null },
          {
            onSuccess: () => {
              toast({ variant: 'success', title: t('saved', { name: unitName(form.unit) }) });
              onDone();
            },
          },
        )
      }
    >
      {existing ? null : (
        <Field label={t('units.unit')}>
          {(c) => (
            <NativeSelect {...c} required value={form.unit} onChange={(e) => set({ unit: e.target.value })}>
              <option value="">{t('choose')}</option>
              {offered.map((u) => (
                <option key={u.code} value={u.code}>
                  {u.name}
                </option>
              ))}
            </NativeSelect>
          )}
        </Field>
      )}
      {isFixed ? (
        <p className="text-sm text-muted-foreground">{t('units.fixed', { unit: unitName(form.unit), base: unitName(product.baseUnit) })}</p>
      ) : (
        <TextField
          label={t('units.factor', { base: unitName(product.baseUnit), unit: form.unit ? unitName(form.unit) : '…' })}
          help={t('units.factorHelp')}
          type="number"
          min={0}
          step="any"
          required
          value={form.factor}
          onChange={(factor) => set({ factor })}
        />
      )}
      <fieldset className="space-y-3">
        <legend className="mb-2 text-sm font-medium">{t('units.uses')}</legend>
        {uses.map((use) => (
          <CheckboxField
            key={use}
            label={t(`units.${use}`)}
            help={t(`units.${use}Help`)}
            checked={form[use]}
            onChange={(checked) => set({ [use]: checked })}
          />
        ))}
      </fieldset>
      {existing ? (
        <CheckboxField label={t('status.active')} help={t('units.activeHelp')} checked={form.isActive} onChange={(isActive) => set({ isActive })} />
      ) : null}
    </FormShell>
  );
}

function Barcodes({ detail: { product, units, barcodes, variants } }: { detail: ProductDetail }) {
  const { t } = useTranslation('catalog');
  const canWrite = usePermissions()(permissions.productsWrite);
  const unitName = useUnitName();
  const remove = useRemoveBarcode(product.id);
  const [adding, setAdding] = useState(false);
  const [removing, setRemoving] = useState<Barcode | null>(null);
  return (
    <Card aria-label={t('barcodes.title')}>
      <div className="mb-3 flex items-start justify-between gap-2">
        <div>
          <h2 className="font-semibold">{t('barcodes.title')}</h2>
          <p className="text-sm text-muted-foreground">{t(variants.length > 0 ? 'barcodes.ofVariants' : 'barcodes.description')}</p>
        </div>
        {canWrite ? (
          <Button variant="outline" size="sm" onClick={() => setAdding(true)}>
            <Plus aria-hidden />
            {t('barcodes.add')}
          </Button>
        ) : null}
      </div>
      {barcodes.length === 0 ? (
        <p className="text-sm text-muted-foreground">{t('barcodes.empty')}</p>
      ) : (
        <ul aria-label={t('barcodes.title')} className="divide-y divide-border">
          {barcodes.map((barcode) => (
            <li key={barcode.id} className="flex items-center justify-between gap-2 py-2 text-sm">
              <span>
                <span className="font-mono">{barcode.code}</span> · {unitName(barcode.unit)}
              </span>
              {canWrite ? (
                <Button variant="ghost" size="icon" aria-label={t('remove', { name: barcode.code })} onClick={() => setRemoving(barcode)}>
                  <Trash2 aria-hidden />
                </Button>
              ) : null}
            </li>
          ))}
        </ul>
      )}
      <FormDialog open={adding} title={t('barcodes.add')} description={t('barcodes.formDescription')} onClose={() => setAdding(false)}>
        <BarcodeForm
          productId={product.id}
          units={[product.baseUnit, ...units.filter((u) => u.isActive).map((u) => u.unit)]}
          onDone={() => setAdding(false)}
        />
      </FormDialog>
      <ConfirmDialog
        open={removing !== null}
        onOpenChange={() => setRemoving(null)}
        title={t('barcodes.removeTitle', { code: removing?.code })}
        description={t('barcodes.removeDescription')}
        confirmLabel={t('removeAction')}
        destructive
        onConfirm={() => {
          if (removing) remove.mutate({ id: removing.id }, { onSuccess: () => toast({ variant: 'success', title: t('barcodes.removed') }) });
        }}
      />
    </Card>
  );
}

function BarcodeForm({ productId, units, onDone }: { productId: string; units: string[]; onDone: () => void }) {
  const { t } = useTranslation('catalog');
  const unitName = useUnitName();
  const add = useAddBarcode(productId);
  const [code, setCode] = useState('');
  const [unit, setUnit] = useState(units[0] ?? '');
  return (
    <FormShell
      error={add.error}
      disabled={add.isPending || !code.trim()}
      onSubmit={() =>
        add.mutate(
          { code, unit },
          {
            onSuccess: (barcode) => {
              toast({ variant: 'success', title: t('saved', { name: barcode.code }) });
              onDone();
            },
          },
        )
      }
    >
      <TextField label={t('barcodes.code')} required maxLength={64} value={code} onChange={setCode} />
      <Field label={t('barcodes.unit')} help={t('barcodes.unitHelp')}>
        {(c) => (
          <NativeSelect {...c} value={unit} onChange={(e) => setUnit(e.target.value)}>
            {units.map((value) => (
              <option key={value} value={value}>
                {unitName(value)}
              </option>
            ))}
          </NativeSelect>
        )}
      </Field>
    </FormShell>
  );
}
