import { Link } from '@tanstack/react-router';
import { useTranslation } from 'react-i18next';
import { visibleNavigation } from './navigation';
import { shell } from './ui-state';
import { useFlags, usePermissions } from '@/shared/auth/me';
import { cn } from '@/shared/lib/cn';
import { shortcutLabels } from '@/shared/shortcuts/keys';
import { getShortcut } from '@/shared/shortcuts/catalog';
import { useIsMac } from '@/shared/shortcuts/context';

export function Sidebar({ open, collapsed }: { open: boolean; collapsed: boolean }) {
  const { t } = useTranslation();
  const isMac = useIsMac();
  const can = usePermissions();
  const isOn = useFlags();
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
          {visibleNavigation(can, isOn).map((section) => (
            <div key={section.id} className="mb-4">
              <h2 className="mb-1 px-2 text-xs font-semibold tracking-wide text-muted-foreground uppercase">
                {t(section.labelKey)}
              </h2>
              <ul className="space-y-0.5">
                {section.items.map((item) => {
                  const Icon = item.icon;
                  const keys = item.shortcut ? shortcutLabels(getShortcut(item.shortcut).keys, isMac) : null;
                  return (
                    <li key={item.id}>
                      <Link
                        to={item.to}
                        onClick={() => shell.setSidebar(false)}
                        className="group flex items-center gap-3 rounded-md px-2 py-2 text-sm text-foreground hover:bg-accent hover:text-accent-foreground"
                        activeProps={{ className: 'bg-accent font-medium text-accent-foreground', 'aria-current': 'page' }}
                        activeOptions={{ exact: item.to === '/' }}
                      >
                        <Icon className="size-4" aria-hidden />
                        <span className="flex-1">{t(item.labelKey)}</span>
                        {keys ? (
                          <span className="hidden text-[11px] text-muted-foreground group-hover:inline" aria-hidden>
                            {keys.map((k) => k.join('+')).join(' ')}
                          </span>
                        ) : null}
                      </Link>
                    </li>
                  );
                })}
              </ul>
            </div>
          ))}
        </nav>
      </aside>
    </>
  );
}
