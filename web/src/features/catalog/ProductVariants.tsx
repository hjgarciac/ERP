import { Link } from '@tanstack/react-router';
import { Pencil, Plus, X } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { permissions, useSaveVariant, type Product } from './api';
import { usePermissions } from '@/shared/auth/me';
import { Button } from '@/shared/ui/button';
import { CheckboxField } from '@/shared/ui/field';
import { FormDialog, FormShell, TextField } from '@/shared/ui/form-dialog';
import { Badge, Card } from '@/shared/ui/misc';
import { toast } from '@/shared/ui/toast-store';

const MAX_ATTRIBUTES = 5;

export function ProductVariants({ product, variants }: { product: Product; variants: Product[] }) {
  const { t } = useTranslation('catalog');
  const canWrite = usePermissions()(permissions.productsWrite);
  const [editing, setEditing] = useState<Product | 'new' | null>(null);
  const existing = editing === 'new' ? null : editing;
  const names = variants[0]?.attributes.map((a) => a.name ?? '') ?? [];
  return (
    <>
      <p className="mb-4 text-sm text-muted-foreground">{t('variants.description')}</p>
      {canWrite ? (
        <Button className="mb-4" onClick={() => setEditing('new')}>
          <Plus aria-hidden />
          {t('variants.new')}
        </Button>
      ) : null}
      {variants.length === 0 ? (
        <p className="text-sm text-muted-foreground">{t('variants.empty')}</p>
      ) : (
        <Card className="overflow-x-auto p-0">
          <table className="w-full text-sm">
            <caption className="sr-only">{t('tabs.variants')}</caption>
            <thead className="border-b border-border text-left">
              <tr>
                <th scope="col" className="px-4 py-2 font-medium">
                  {t('fields.sku')}
                </th>
                {names.map((name) => (
                  <th key={name} scope="col" className="px-4 py-2 font-medium">
                    {name}
                  </th>
                ))}
                <th scope="col" className="px-4 py-2 font-medium">
                  {t('fields.status')}
                </th>
                {canWrite ? (
                  <th scope="col" className="px-4 py-2 text-right font-medium">
                    {t('fields.actions')}
                  </th>
                ) : null}
              </tr>
            </thead>
            <tbody className="divide-y divide-border">
              {variants.map((variant) => (
                <tr key={variant.id}>
                  <td className="px-4 py-2">
                    <Link
                      to="/catalog/products/$productId"
                      params={{ productId: variant.id }}
                      className="font-mono text-xs text-primary hover:underline"
                    >
                      {variant.sku}
                    </Link>
                  </td>
                  {names.map((name) => (
                    <td key={name} className="px-4 py-2">
                      {variant.attributes.find((a) => a.name === name)?.value ?? '—'}
                    </td>
                  ))}
                  <td className="px-4 py-2">
                    <Badge>{t(variant.isActive ? 'status.active' : 'status.inactive')}</Badge>
                  </td>
                  {canWrite ? (
                    <td className="px-4 py-2 text-right">
                      <Button variant="ghost" size="icon" aria-label={t('edit', { name: variant.sku })} onClick={() => setEditing(variant)}>
                        <Pencil aria-hidden />
                      </Button>
                    </td>
                  ) : null}
                </tr>
              ))}
            </tbody>
          </table>
        </Card>
      )}
      <FormDialog
        open={editing !== null}
        title={existing ? t('edit', { name: existing.name }) : t('variants.new')}
        description={t('variants.formDescription')}
        onClose={() => setEditing(null)}
      >
        <VariantForm productId={product.id} existing={existing} names={names} onDone={() => setEditing(null)} />
      </FormDialog>
    </>
  );
}

/** @param names Atributos que ya llevan las variantes del producto: la primera los define y las demás solo dan sus valores. */
export function VariantForm({
  productId,
  existing,
  names,
  onDone,
}: {
  productId: string;
  existing: Product | null;
  names: string[];
  onDone: () => void;
}) {
  const { t } = useTranslation('catalog');
  const save = useSaveVariant(productId);
  const definesNames = names.length === 0;
  const [sku, setSku] = useState(existing?.sku ?? '');
  const [isActive, setIsActive] = useState(existing?.isActive ?? true);
  const [attributes, setAttributes] = useState(() =>
    definesNames
      ? [{ name: '', value: '' }]
      : names.map((name) => ({ name, value: existing?.attributes.find((a) => a.name === name)?.value ?? '' })),
  );
  const setAt = (index: number, change: { name?: string; value?: string }) =>
    setAttributes(attributes.map((attribute, i) => (i === index ? { ...attribute, ...change } : attribute)));
  const isComplete = attributes.every((a) => a.name.trim() && a.value.trim());

  return (
    <FormShell
      error={save.error}
      disabled={save.isPending || !sku.trim() || !isComplete}
      onSubmit={() =>
        save.mutate(
          { id: existing?.id ?? null, sku, attributes, isActive, rowVersion: existing?.rowVersion ?? null },
          {
            onSuccess: (variant) => {
              toast({ variant: 'success', title: t('saved', { name: variant.name }) });
              onDone();
            },
          },
        )
      }
    >
      <TextField label={t('fields.sku')} required maxLength={64} value={sku} onChange={setSku} />
      {attributes.map((attribute, index) =>
        definesNames ? (
          // Solo se añaden al final y se quitan: la posición los identifica.
          <div key={index} className="grid grid-cols-[1fr_1fr_auto] items-end gap-2">
            <TextField
              label={t('variants.attribute', { number: index + 1 })}
              required
              maxLength={40}
              value={attribute.name}
              onChange={(name) => setAt(index, { name })}
            />
            <TextField
              label={t('variants.value', { number: index + 1 })}
              required
              maxLength={40}
              value={attribute.value}
              onChange={(value) => setAt(index, { value })}
            />
            <Button
              variant="ghost"
              size="icon"
              disabled={attributes.length === 1}
              aria-label={t('variants.removeAttribute', { number: index + 1 })}
              onClick={() => setAttributes(attributes.filter((_, i) => i !== index))}
            >
              <X aria-hidden />
            </Button>
          </div>
        ) : (
          <TextField
            key={attribute.name}
            label={attribute.name}
            required
            maxLength={40}
            value={attribute.value}
            onChange={(value) => setAt(index, { value })}
          />
        ),
      )}
      {definesNames ? (
        <>
          <p className="text-xs text-muted-foreground">{t('variants.attributesHelp')}</p>
          <Button
            variant="outline"
            size="sm"
            disabled={attributes.length === MAX_ATTRIBUTES}
            onClick={() => setAttributes([...attributes, { name: '', value: '' }])}
          >
            <Plus aria-hidden />
            {t('variants.addAttribute')}
          </Button>
        </>
      ) : null}
      {existing ? (
        <CheckboxField label={t('status.active')} help={t('products.activeHelp')} checked={isActive} onChange={setIsActive} />
      ) : null}
    </FormShell>
  );
}
