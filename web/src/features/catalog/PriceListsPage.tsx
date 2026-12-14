import { useNavigate, useSearch } from '@tanstack/react-router';
import { Pencil, Plus } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { permissions, usePriceLists, type PriceList } from './api';
import { PriceListForm } from './PriceForms';
import { PriceTable } from './PriceTable';
import { usePermissions } from '@/shared/auth/me';
import { useFormat } from '@/shared/i18n/useFormat';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { Button } from '@/shared/ui/button';
import { ErrorState } from '@/shared/ui/ErrorState';
import { FormDialog } from '@/shared/ui/form-dialog';
import { Field } from '@/shared/ui/field';
import { NativeSelect } from '@/shared/ui/input';
import { Badge, Card, PageHeader, Spinner } from '@/shared/ui/misc';

export function PriceListsPage() {
  const { t } = useTranslation('catalog');
  const canWrite = usePermissions()(permissions.pricesWrite);
  const lists = usePriceLists();
  const { list: chosenId } = useSearch({ from: '/app/catalog/price-lists' });
  const navigate = useNavigate();
  const [editing, setEditing] = useState<PriceList | 'new' | null>(null);
  const existing = editing === 'new' ? null : editing;
  usePageTitle(t('lists.title'));

  const items = lists.data?.items ?? [];
  const selected = items.find((l) => l.id === chosenId) ?? items.find((l) => l.isDefault) ?? items[0];
  const select = (list: string) => void navigate({ to: '/catalog/price-lists', search: { list }, replace: true });
  return (
    <>
      <PageHeader
        title={t('lists.title')}
        description={t('lists.description')}
        actions={
          canWrite && lists.data ? (
            <Button onClick={() => setEditing('new')}>
              <Plus aria-hidden />
              {t('lists.new')}
            </Button>
          ) : null
        }
      />
      {lists.isPending ? (
        <Spinner label={t('common:table.loading')} />
      ) : lists.isError && !lists.data ? (
        <ErrorState error={lists.error} onRetry={() => void lists.refetch()} />
      ) : selected ? (
        <>
          <Card className="mb-6 flex flex-wrap items-end justify-between gap-4">
            <div className="w-full max-w-sm">
              <Field label={t('prices.list')}>
                {(c) => (
                  <NativeSelect {...c} value={selected.id} onChange={(e) => select(e.target.value)}>
                    {items.map((list) => (
                      <option key={list.id} value={list.id}>
                        {`${list.name} (${list.currency})`}
                      </option>
                    ))}
                  </NativeSelect>
                )}
              </Field>
            </div>
            <ListSummary list={selected} />
            {canWrite ? (
              <Button variant="outline" aria-label={t('edit', { name: selected.name })} onClick={() => setEditing(selected)}>
                <Pencil aria-hidden />
                {t('change')}
              </Button>
            ) : null}
          </Card>
          <PriceTable key={selected.id} lists={items} priceList={selected} caption={t('prices.ofList', { name: selected.name })} />
        </>
      ) : (
        <p className="text-sm text-muted-foreground">{t('lists.empty')}</p>
      )}
      <FormDialog
        open={editing !== null}
        title={existing ? t('edit', { name: existing.name }) : t('lists.new')}
        description={t('lists.formDescription')}
        onClose={() => setEditing(null)}
      >
        <PriceListForm
          existing={existing}
          currencies={lists.data?.currencies ?? []}
          isFirst={items.length === 0}
          onDone={(list) => {
            setEditing(null);
            select(list.id);
          }}
        />
      </FormDialog>
    </>
  );
}

function ListSummary({ list }: { list: PriceList }) {
  const { t } = useTranslation('catalog');
  const format = useFormat();
  const validity =
    list.validFrom && list.validTo
      ? t('prices.range', { from: format.date(list.validFrom), to: format.date(list.validTo) })
      : list.validFrom
        ? t('prices.openRange', { from: format.date(list.validFrom) })
        : list.validTo
          ? t('lists.until', { to: format.date(list.validTo) })
          : null;
  return (
    <div className="flex flex-1 flex-wrap items-center gap-2">
      {list.isDefault ? <Badge className="border-primary text-primary">{t('lists.defaultOf', { currency: list.currency })}</Badge> : null}
      <Badge>{t(list.pricesIncludeTax ? 'prices.withTax' : 'prices.withoutTax')}</Badge>
      {list.isActive ? null : <Badge>{t('lists.inactive')}</Badge>}
      {validity ? <Badge>{validity}</Badge> : null}
    </div>
  );
}
