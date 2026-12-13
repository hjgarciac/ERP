import { ArrowDown, ArrowUp, GripVertical, RotateCcw } from 'lucide-react';
import { useState, type DragEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { useMenuSettings, useSaveMenu, type MenuSetting, type MenuSettings } from './api';
import { change, moveTo, siblingsOf, toDefaults, toRequest, type MenuDraft } from './menuDraft';
import { MenuIcon } from '@/shared/layout/MenuIcon';
import { cn } from '@/shared/lib/cn';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { Button } from '@/shared/ui/button';
import { ErrorState } from '@/shared/ui/ErrorState';
import { Input } from '@/shared/ui/input';
import { Card, PageHeader, Spinner } from '@/shared/ui/misc';
import { toast } from '@/shared/ui/toast-store';

const LABEL_MAX_LENGTH = 60;

/** El administrador organiza el menú para toda la organización: orden, visibilidad y nombres. */
export function MenuPage() {
  const { t } = useTranslation('platform');
  const settings = useMenuSettings();
  usePageTitle(t('menuPage.title'));
  return (
    <>
      <PageHeader title={t('menuPage.title')} description={t('menuPage.description')} />
      {settings.data ? (
        // Otra versión del menú (guardada aquí o por otra persona) empieza la edición de nuevo.
        <MenuEditor key={settings.data.version} settings={settings.data} onReload={() => void settings.refetch()} />
      ) : settings.isError ? (
        <ErrorState error={settings.error} onRetry={() => void settings.refetch()} />
      ) : (
        <Spinner label={t('common:table.loading')} />
      )}
    </>
  );
}

const nameOf = (item: MenuSetting) => item.label?.trim() || item.defaultLabel;

const same = (a: MenuDraft, b: MenuDraft) => JSON.stringify(toRequest(a)) === JSON.stringify(toRequest(b));

function MenuEditor({ settings, onReload }: { settings: MenuSettings; onReload: () => void }) {
  const { t } = useTranslation('platform');
  const save = useSaveMenu(() => toast({ variant: 'success', title: t('menuPage.saved') }));
  const [draft, setDraft] = useState<MenuDraft>(settings.items);
  const [announcement, setAnnouncement] = useState('');
  const [dragged, setDragged] = useState<MenuSetting | null>(null);
  const [target, setTarget] = useState<string | null>(null);
  const conflict = save.error?.status === 409;

  const move = (item: MenuSetting, targetCode: string) => {
    const next = moveTo(draft, item.code, targetCode);
    const siblings = siblingsOf(next, item.parentCode);
    setDraft(next);
    setAnnouncement(
      t('menuPage.moved', { name: nameOf(item), position: siblings.findIndex((s) => s.code === item.code) + 1, total: siblings.length }),
    );
  };

  const drag = {
    start: (item: MenuSetting, event: DragEvent<HTMLElement>) => {
      event.dataTransfer.effectAllowed = 'move';
      // Firefox no empieza a arrastrar sin datos. Se ve moverse la fila, no solo el asa.
      event.dataTransfer.setData('text/plain', item.code);
      const row = event.currentTarget.parentElement;
      if (row) event.dataTransfer.setDragImage(row, 16, 16);
      setDragged(item);
    },
    /** Solo entre hermanos. Si no lo son, el evento sube: sobre un hijo también se suelta en su grupo. */
    over: (item: MenuSetting, event: DragEvent<HTMLElement>) => {
      if (dragged?.parentCode !== item.parentCode) return;
      event.preventDefault();
      event.stopPropagation();
      setTarget(item.code);
    },
    drop: (item: MenuSetting, event: DragEvent<HTMLElement>) => {
      if (dragged?.parentCode !== item.parentCode) return;
      event.preventDefault();
      event.stopPropagation();
      if (dragged.code !== item.code) move(dragged, item.code);
      drag.end();
    },
    end: () => {
      setDragged(null);
      setTarget(null);
    },
  };

  const renderGroup = (parent: MenuSetting | null, parentHidden: boolean) => {
    const siblings = siblingsOf(draft, parent?.code ?? null);
    if (siblings.length === 0) return null;
    return (
      <ul
        aria-label={parent ? t('menuPage.group', { name: nameOf(parent) }) : t('menuPage.title')}
        className={parent ? 'ml-4 border-l border-border pl-3 sm:ml-7' : 'space-y-3'}
      >
        {siblings.map((item, index) => {
          const isTarget = target === item.code && dragged?.code !== item.code;
          const isAfter = dragged !== null && siblings.findIndex((s) => s.code === dragged.code) < index;
          const isHidden = parentHidden || item.hidden;
          return (
            // El arrastre es un atajo para el ratón; con teclado y en pantallas táctiles están los botones de subir y bajar.
            <li
              key={item.code}
              onDragOver={(event) => drag.over(item, event)}
              onDrop={(event) => drag.drop(item, event)}
              className={cn(
                'border-y-2 border-transparent',
                isTarget && (isAfter ? 'border-b-primary' : 'border-t-primary'),
                dragged?.code === item.code && 'opacity-50',
              )}
            >
              <Row
                item={item}
                dimmed={isHidden}
                disabled={save.isPending}
                previous={siblings[index - 1]}
                next={siblings[index + 1]}
                onMove={(other) => move(item, other.code)}
                onChange={(patch) => setDraft(change(draft, item.code, patch))}
                onDragStart={(event) => drag.start(item, event)}
                onDragEnd={drag.end}
              />
              {renderGroup(item, isHidden)}
            </li>
          );
        })}
      </ul>
    );
  };

  return (
    <form
      noValidate
      className="max-w-3xl space-y-4"
      onSubmit={(event) => {
        event.preventDefault();
        if (!save.isPending) save.mutate({ version: settings.version, items: toRequest(draft) });
      }}
    >
      <p className="text-sm text-muted-foreground">{t('menuPage.help')}</p>
      <Card className="p-3 sm:p-5">{renderGroup(null, false)}</Card>
      <p role="status" className="sr-only">
        {announcement}
      </p>
      {save.error ? <ErrorState error={save.error} {...(conflict ? { onRetry: onReload } : {})} /> : null}
      <div className="flex flex-wrap gap-2">
        <Button type="submit" disabled={save.isPending || same(draft, settings.items)}>
          {t('common:actions.save')}
        </Button>
        <Button variant="ghost" disabled={save.isPending || same(draft, toDefaults(draft))} onClick={() => setDraft(toDefaults(draft))}>
          <RotateCcw aria-hidden />
          {t('menuPage.restore')}
        </Button>
      </div>
    </form>
  );
}

interface RowProps {
  item: MenuSetting;
  dimmed: boolean;
  disabled: boolean;
  previous: MenuSetting | undefined;
  next: MenuSetting | undefined;
  onMove: (other: MenuSetting) => void;
  onChange: (patch: Partial<Pick<MenuSetting, 'hidden' | 'label'>>) => void;
  onDragStart: (event: DragEvent<HTMLElement>) => void;
  onDragEnd: () => void;
}

function Row({ item, dimmed, disabled, previous, next, onMove, onChange, onDragStart, onDragEnd }: RowProps) {
  const { t } = useTranslation('platform');
  // Con su nombre original: no cambia mientras se escribe otro.
  const name = item.defaultLabel;
  return (
    <div className="flex items-center gap-1 rounded-md py-1 sm:gap-2" data-testid={`menu-row-${item.code}`}>
      <span
        draggable={!disabled}
        onDragStart={onDragStart}
        onDragEnd={onDragEnd}
        title={t('menuPage.drag')}
        className="hidden cursor-grab p-1 text-muted-foreground active:cursor-grabbing pointer-fine:block"
        aria-hidden
      >
        <GripVertical className="size-4" />
      </span>
      <MenuIcon name={item.icon} className={cn('size-4 shrink-0 text-muted-foreground', dimmed && 'opacity-50')} />
      <Input
        className={cn('flex-1', item.route === null && 'font-semibold', dimmed && 'text-muted-foreground line-through')}
        aria-label={t('menuPage.name', { name })}
        placeholder={name}
        maxLength={LABEL_MAX_LENGTH}
        value={item.label ?? ''}
        disabled={disabled}
        onChange={(event) => onChange({ label: event.target.value || null })}
      />
      <label className={cn('flex items-center gap-1.5 text-sm', !item.canHide && 'text-muted-foreground')} title={item.canHide ? undefined : t('menuPage.required')}>
        <input
          type="checkbox"
          className="size-4 accent-primary"
          aria-label={t(item.canHide ? 'menuPage.show' : 'menuPage.showRequired', { name })}
          checked={!item.hidden}
          disabled={disabled || !item.canHide}
          onChange={(event) => onChange({ hidden: !event.target.checked })}
        />
        <span className="hidden sm:inline" aria-hidden>
          {t('menuPage.visible')}
        </span>
      </label>
      {(
        [
          ['menuPage.up', ArrowUp, previous],
          ['menuPage.down', ArrowDown, next],
        ] as const
      ).map(([label, Arrow, other]) => (
        <Button
          key={label}
          variant="ghost"
          size="icon"
          className="size-8"
          aria-label={t(label, { name })}
          // Sin "disabled" al llegar al extremo: el foco se perdería a mitad de camino.
          aria-disabled={disabled || !other}
          onClick={() => {
            if (other && !disabled) onMove(other);
          }}
        >
          <Arrow className={cn(!other && 'opacity-30')} aria-hidden />
        </Button>
      ))}
    </div>
  );
}
