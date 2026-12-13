import { Link } from '@tanstack/react-router';
import { Star } from 'lucide-react';
import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { shortcutOf, useMenu, useMenuShortcuts, useToggleFavorite, type MenuItem, type MenuPage } from './menu';
import { MenuIcon } from './MenuIcon';
import { shell } from './ui-state';
import { cn } from '@/shared/lib/cn';
import { getShortcut } from '@/shared/shortcuts/catalog';
import { useIsMac } from '@/shared/shortcuts/context';
import { shortcutLabels } from '@/shared/shortcuts/keys';
import { ErrorState } from '@/shared/ui/ErrorState';
import { Spinner } from '@/shared/ui/misc';

export function Sidebar({ open, collapsed }: { open: boolean; collapsed: boolean }) {
  const { t } = useTranslation();
  return (
    <>
      {/* Capa para cerrar el menú en pantallas pequeñas. */}
      {open ? (
        <button
          type="button"
          tabIndex={-1}
          aria-label={t('nav.closeMenu')}
          className="fixed inset-0 z-30 bg-black/40 lg:hidden"
          onClick={() => shell.setSidebar(false)}
        />
      ) : null}
      <aside
        id="app-sidebar"
        className={cn(
          'fixed inset-y-0 left-0 z-40 flex w-64 flex-col border-r border-border bg-sidebar transition-transform lg:static lg:translate-x-0',
          open ? 'translate-x-0' : '-translate-x-full',
          collapsed && 'lg:hidden',
        )}
      >
        <div className="flex h-14 items-center gap-2 border-b border-border px-4">
          <img src="/favicon.svg" alt="" className="size-7" />
          <span className="font-semibold">{t('app.name')}</span>
        </div>
        <nav aria-label={t('nav.main')} className="flex-1 overflow-y-auto p-3">
          <Menu />
        </nav>
      </aside>
    </>
  );
}

function Menu() {
  const { t } = useTranslation();
  const menu = useMenu();
  const { favorites, isReady } = useMenuShortcuts();
  if (!menu.data) {
    return menu.isError ? (
      <ErrorState error={menu.error} onRetry={() => void menu.refetch()} />
    ) : (
      <Spinner className="p-2 text-sm" label={t('nav.loading')} />
    );
  }

  const items = menu.data;
  const favoriteCodes = new Set(favorites.map((f) => f.code));
  const entry = (page: MenuPage) => (
    <Page page={page} isFavorite={favoriteCodes.has(page.code)} canFavorite={isReady} />
  );
  const roots = items.filter((item) => item.parentCode === null);
  return (
    <>
      {favorites.length > 0 ? (
        <Section title={t('nav.favorites')}>
          {favorites.map((page) => (
            <li key={page.code}>{entry(page)}</li>
          ))}
        </Section>
      ) : null}
      {roots.map((root) => (
        // Un ítem de primer nivel sin hijos es un enlace suelto; los demás encabezan su sección.
        <Section key={root.code} title={root.route === null ? root.label : undefined}>
          {root.route === null ? null : <li>{entry({ ...root, route: root.route })}</li>}
          <Branch items={items} parent={root} entry={entry} />
        </Section>
      ))}
    </>
  );
}

function Section({ title, children }: { title: string | undefined; children: ReactNode }) {
  return (
    <div className="mb-4">
      {title === undefined ? null : (
        <h2 className="mb-1 px-2 text-xs font-semibold tracking-wide text-muted-foreground uppercase">{title}</h2>
      )}
      <ul className="space-y-0.5">{children}</ul>
    </div>
  );
}

function Branch({ items, parent, entry }: { items: readonly MenuItem[]; parent: MenuItem; entry: (page: MenuPage) => ReactNode }) {
  return items
    .filter((item) => item.parentCode === parent.code)
    .map((item) => (
      <li key={item.code}>
        {item.route === null ? (
          <span className="block px-2 pt-2 pb-1 text-xs font-medium text-muted-foreground">{item.label}</span>
        ) : (
          entry({ ...item, route: item.route })
        )}
        {items.some((child) => child.parentCode === item.code) ? (
          <ul className="ml-3 space-y-0.5 border-l border-border pl-2">
            <Branch items={items} parent={item} entry={entry} />
          </ul>
        ) : null}
      </li>
    ));
}

function Page({ page, isFavorite, canFavorite }: { page: MenuPage; isFavorite: boolean; canFavorite: boolean }) {
  const { t } = useTranslation();
  const isMac = useIsMac();
  const toggle = useToggleFavorite();
  const shortcut = shortcutOf(page.route);
  const keys = shortcut ? shortcutLabels(getShortcut(shortcut).keys, isMac) : null;
  return (
    <div className="group flex items-center rounded-md hover:bg-accent">
      <Link
        to={page.route}
        onClick={() => shell.setSidebar(false)}
        className="flex min-w-0 flex-1 items-center gap-3 rounded-md px-2 py-2 text-sm text-foreground hover:text-accent-foreground"
        activeProps={{ className: 'bg-accent font-medium text-accent-foreground', 'aria-current': 'page' }}
        activeOptions={{ exact: page.route === '/' }}
      >
        <MenuIcon name={page.icon} className="size-4 shrink-0" />
        <span className="min-w-0 flex-1 truncate" title={page.label}>
          {page.label}
        </span>
        {keys ? (
          <span className="hidden text-[11px] text-muted-foreground group-hover:inline" aria-hidden>
            {keys.map((k) => k.join('+')).join(' ')}
          </span>
        ) : null}
      </Link>
      <button
        type="button"
        aria-pressed={isFavorite}
        aria-label={t('nav.favorite', { name: page.label })}
        disabled={!canFavorite}
        onClick={() => toggle.mutate({ code: page.code, favorite: !isFavorite })}
        className={cn(
          'shrink-0 rounded-md p-2 text-muted-foreground hover:text-foreground focus-visible:opacity-100',
          // Sin ratón no hay "pasar por encima": en pantallas táctiles siempre se ve.
          isFavorite ? 'opacity-100' : 'opacity-0 group-hover:opacity-100 pointer-coarse:opacity-100',
        )}
      >
        <Star className={cn('size-3.5', isFavorite && 'fill-current')} aria-hidden />
      </button>
    </div>
  );
}
