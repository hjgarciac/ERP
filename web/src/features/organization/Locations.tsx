import { ChevronDown, ChevronRight, Pencil, Plus } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { permissions, useLocations, type Location, type Warehouse } from './api';
import { FormDialog } from '@/shared/ui/form-dialog';
import { LocationForm } from './StructureForms';
import { usePermissions } from '@/shared/auth/me';
import { Button } from '@/shared/ui/button';
import { ErrorState } from '@/shared/ui/ErrorState';
import { Badge, Card, Spinner } from '@/shared/ui/misc';

type Editing = { existing: Location } | { parent: Location | null };

/** Árbol de ubicaciones de un almacén. Cada nivel se pide al desplegarlo. */
export function Locations({ warehouse }: { warehouse: Warehouse }) {
  const { t } = useTranslation('organization');
  const canManage = usePermissions()(permissions.locationsManage);
  const [editing, setEditing] = useState<Editing | null>(null);
  const existing = editing && 'existing' in editing ? editing.existing : null;
  const parent = editing && 'parent' in editing ? editing.parent : null;
  return (
    <Card className="mt-8" aria-labelledby="locations">
      <div className="mb-3 flex flex-wrap items-center justify-between gap-4">
        <h2 id="locations" className="text-lg font-semibold">
          {t('locations.title', { name: warehouse.name })}
        </h2>
        {canManage ? (
          <Button variant="outline" onClick={() => setEditing({ parent: null })}>
            <Plus aria-hidden />
            {t('locations.new')}
          </Button>
        ) : null}
      </div>
      <Level warehouseId={warehouse.id} parentId={null} {...(canManage ? { onEdit: setEditing } : {})} />
      <FormDialog
        open={editing !== null}
        title={existing ? t('edit', { name: existing.name }) : parent ? t('locations.newIn', { name: parent.name }) : t('locations.new')}
        description={t('locations.formDescription')}
        onClose={() => setEditing(null)}
      >
        <LocationForm
          warehouseId={warehouse.id}
          existing={existing}
          parentId={existing ? existing.parentId : (parent?.id ?? null)}
          onDone={() => setEditing(null)}
        />
      </FormDialog>
    </Card>
  );
}

function Level({ warehouseId, parentId, onEdit }: { warehouseId: string; parentId: string | null; onEdit?: (editing: Editing) => void }) {
  const { t } = useTranslation('organization');
  const locations = useLocations(warehouseId, parentId);
  if (locations.isPending) return <Spinner label={t('common:table.loading')} />;
  if (locations.isError) return <ErrorState error={locations.error} onRetry={() => void locations.refetch()} />;
  const items = locations.data.pages.flatMap((page) => page.items);
  if (items.length === 0) return <p className="py-2 text-sm text-muted-foreground">{t('locations.empty')}</p>;
  return (
    <>
      <ul className={parentId === null ? undefined : 'ml-3 border-l border-border pl-3'}>
        {items.map((location) => (
          <Node key={location.id} warehouseId={warehouseId} location={location} {...(onEdit ? { onEdit } : {})} />
        ))}
      </ul>
      {locations.hasNextPage ? (
        <Button variant="outline" size="sm" disabled={locations.isFetchingNextPage} onClick={() => void locations.fetchNextPage()}>
          {t('locations.more')}
        </Button>
      ) : null}
    </>
  );
}

function Node({ warehouseId, location, onEdit }: { warehouseId: string; location: Location; onEdit?: (editing: Editing) => void }) {
  const { t } = useTranslation('organization');
  const [expanded, setExpanded] = useState(false);
  const Chevron = expanded ? ChevronDown : ChevronRight;
  return (
    <li>
      <div className="flex items-center gap-2 py-1 text-sm">
        {location.hasChildren ? (
          <Button
            variant="ghost"
            size="icon"
            aria-expanded={expanded}
            aria-label={t('locations.contents', { name: location.name })}
            onClick={() => setExpanded(!expanded)}
          >
            <Chevron aria-hidden />
          </Button>
        ) : (
          <span className="size-9" aria-hidden />
        )}
        <span className="font-medium">{location.code}</span>
        <span className="min-w-0 flex-1 truncate">{location.name}</span>
        {location.isActive ? null : <Badge>{t('isInactive')}</Badge>}
        {onEdit ? (
          <>
            <Button variant="ghost" size="icon" aria-label={t('locations.newIn', { name: location.name })} onClick={() => onEdit({ parent: location })}>
              <Plus aria-hidden />
            </Button>
            <Button variant="ghost" size="icon" aria-label={t('edit', { name: location.name })} onClick={() => onEdit({ existing: location })}>
              <Pencil aria-hidden />
            </Button>
          </>
        ) : null}
      </div>
      {expanded && location.hasChildren ? (
        <Level warehouseId={warehouseId} parentId={location.id} {...(onEdit ? { onEdit } : {})} />
      ) : null}
    </li>
  );
}
