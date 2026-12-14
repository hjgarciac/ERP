import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Badge, Card } from '@/shared/ui/misc';

interface Item {
  id: string;
  name: string;
  isPrimary: boolean;
  isActive: boolean;
}

/** Contactos o direcciones como tarjetas: la principal primero y las inactivas al final. */
export function ItemList<T extends Item>({
  label,
  empty,
  items,
  render,
  action,
}: {
  label: string;
  empty: string;
  items: T[];
  render: (item: T) => ReactNode;
  action: (item: T) => ReactNode;
}) {
  const { t } = useTranslation('parties');
  if (items.length === 0) return <p className="text-sm text-muted-foreground">{empty}</p>;
  const rank = (item: Item) => (item.isPrimary ? 0 : item.isActive ? 1 : 2);
  return (
    <ul aria-label={label} className="grid gap-4 md:grid-cols-2">
      {[...items]
        .sort((a, b) => rank(a) - rank(b))
        .map((item) => (
          <li key={item.id}>
            <Card className="flex h-full items-start justify-between gap-2 text-sm">
              <div className="min-w-0 space-y-1 break-words">
                <div className="flex flex-wrap items-center gap-2">
                  <span className="font-medium">{item.name}</span>
                  {item.isPrimary ? <Badge>{t('primary')}</Badge> : null}
                  {item.isActive ? null : <Badge>{t('status.inactive')}</Badge>}
                </div>
                {render(item)}
              </div>
              {action(item)}
            </Card>
          </li>
        ))}
    </ul>
  );
}
