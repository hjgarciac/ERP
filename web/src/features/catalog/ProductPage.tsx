import { Link, useNavigate, useParams, useSearch } from '@tanstack/react-router';
import { ArrowLeft, Pencil } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { permissions, useCategories, useProduct, useTaxCategories, useUnitName, useWithholdingCategories, type Product, type ProductDetail } from './api';
import { KitComponents } from './KitComponents';
import { ProductForm } from './ProductForm';
import { ProductPrices } from './ProductPrices';
import { ProductUnits } from './ProductUnits';
import { ProductVariants, VariantForm } from './ProductVariants';
import { productTabs, toProductTab, type ProductTab } from './tabs';
import { usePermissions } from '@/shared/auth/me';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { Button } from '@/shared/ui/button';
import { ErrorState } from '@/shared/ui/ErrorState';
import { FormDialog } from '@/shared/ui/form-dialog';
import { Badge, Card, PageHeader, Spinner } from '@/shared/ui/misc';
import { Row } from '@/shared/ui/row';
import { Tabs, TabsContent, TabsList, TabsTrigger } from '@/shared/ui/tabs';

const route = '/app/catalog/products/$productId';

export function ProductPage() {
  const { t } = useTranslation('catalog');
  const { productId } = useParams({ from: route });
  const product = useProduct(productId);
  usePageTitle(product.data?.product.name ?? t('products.title'));

  return (
    <>
      <Link to="/catalog/products" className="mb-4 inline-flex items-center gap-1 text-sm text-muted-foreground hover:text-foreground">
        <ArrowLeft className="size-4" aria-hidden />
        {t('products.back')}
      </Link>
      {product.isPending ? (
        <Spinner label={t('common:table.loading')} />
      ) : product.isError && !product.data ? (
        <ErrorState error={product.error} onRetry={() => void product.refetch()} />
      ) : (
        // De una variante a su producto principal cambia la ficha entera.
        <ProductFile key={productId} detail={product.data} />
      )}
    </>
  );
}

function ProductFile({ detail }: { detail: ProductDetail }) {
  const { t } = useTranslation('catalog');
  const canReadPrices = usePermissions()(permissions.pricesRead);
  const { product } = detail;
  const search = useSearch({ from: route });
  const navigate = useNavigate();
  const applies: Record<ProductTab, boolean> = {
    general: true,
    units: true,
    variants: product.parentId === null && product.type !== 'kit',
    components: product.type === 'kit',
    prices: canReadPrices,
  };
  const tabs = productTabs.filter((name) => applies[name]);
  const tab = tabs.find((name) => name === search.tab) ?? productTabs[0];

  return (
    <>
      <PageHeader title={product.name} description={product.sku} actions={<EditProduct detail={detail} />} />
      <Tabs
        value={tab}
        onValueChange={(value) =>
          void navigate({ to: '/catalog/products/$productId', params: { productId: product.id }, search: toProductTab(value), replace: true })
        }
      >
        <TabsList aria-label={t('tabs.label', { name: product.name })}>
          {tabs.map((value) => (
            <TabsTrigger key={value} value={value}>
              {t(`tabs.${value}`)}
            </TabsTrigger>
          ))}
        </TabsList>
        <TabsContent value="general">
          <General detail={detail} />
        </TabsContent>
        <TabsContent value="units">
          <ProductUnits detail={detail} />
        </TabsContent>
        {applies.variants ? (
          <TabsContent value="variants">
            <ProductVariants product={product} variants={detail.variants} />
          </TabsContent>
        ) : null}
        {applies.components ? (
          <TabsContent value="components">
            <KitComponents productId={product.id} components={detail.components} />
          </TabsContent>
        ) : null}
        {applies.prices ? (
          <TabsContent value="prices">
            <ProductPrices detail={detail} />
          </TabsContent>
        ) : null}
      </Tabs>
    </>
  );
}

function EditProduct({ detail: { product } }: { detail: ProductDetail }) {
  const { t } = useTranslation('catalog');
  const canWrite = usePermissions()(permissions.productsWrite);
  const [editing, setEditing] = useState(false);
  const done = () => setEditing(false);
  if (!canWrite) return null;
  return (
    <>
      <Button variant="outline" onClick={() => setEditing(true)}>
        <Pencil aria-hidden />
        {t('change')}
      </Button>
      <FormDialog
        open={editing}
        title={t('edit', { name: product.name })}
        description={t(product.parentId ? 'variants.formDescription' : 'products.formDescription')}
        onClose={done}
      >
        {product.parentId ? (
          <VariantForm productId={product.parentId} existing={product} names={product.attributes.map((a) => a.name ?? '')} onDone={done} />
        ) : (
          <ProductForm existing={product} onDone={done} />
        )}
      </FormDialog>
    </>
  );
}

function General({ detail: { product, parent } }: { detail: ProductDetail }) {
  const { t } = useTranslation('catalog');
  const unitName = useUnitName();
  const category = useCategories().data?.find((c) => c.id === product.categoryId)?.name;
  const taxCategory = useTaxCategories().data?.find((c) => c.key === product.taxCategory)?.name ?? product.taxCategory;
  const withholdingCategory =
    useWithholdingCategories().data?.find((c) => c.key === product.withholdingCategory)?.name ?? product.withholdingCategory;
  const tracking = trackingOf(product).map((key) => t(`fields.${key}`));
  return (
    <Card>
      <dl className="grid grid-cols-[auto_1fr] gap-x-6 gap-y-2 text-sm">
        <Row label={t('fields.status')}>
          <Badge>{t(product.isActive ? 'status.active' : 'status.inactive')}</Badge>
        </Row>
        <Row label={t('fields.sku')}>{product.sku}</Row>
        {parent ? (
          <Row label={t('variants.parent')}>
            <Link to="/catalog/products/$productId" params={{ productId: parent.id }} className="text-primary hover:underline">
              {parent.name}
            </Link>
          </Row>
        ) : null}
        {product.attributes.map((attribute) => (
          <Row key={attribute.name} label={attribute.name ?? ''}>
            {attribute.value}
          </Row>
        ))}
        <Row label={t('fields.type')}>{t(`types.${product.type}`, { defaultValue: product.type })}</Row>
        <Row label={t('fields.baseUnit')}>{unitName(product.baseUnit)}</Row>
        <Row label={t('fields.category')}>{category ?? '—'}</Row>
        <Row label={t('fields.taxCategory')}>{taxCategory ?? '—'}</Row>
        <Row label={t('fields.withholdingCategory')}>{withholdingCategory ?? '—'}</Row>
        {product.type === 'stockable' ? (
          <>
            <Row label={t('fields.costingMethod')}>{t(`costing.${product.costingMethod}`, { defaultValue: product.costingMethod })}</Row>
            <Row label={t('products.tracking')}>{tracking.length > 0 ? tracking.join(', ') : t('products.noTracking')}</Row>
          </>
        ) : null}
      </dl>
    </Card>
  );
}

const trackingOf = (product: Product) =>
  (['tracksLots', 'tracksExpiry', 'tracksSerials', 'isWeighable'] as const).filter((key) => product[key]);
