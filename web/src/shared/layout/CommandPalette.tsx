import { useNavigate } from '@tanstack/react-router';
import { Command } from 'cmdk';
import { CircleHelp, Languages, LogOut, Monitor, Moon, Sun } from 'lucide-react';
import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { visibleNavigation } from './navigation';
import { shell } from './ui-state';
import { useFlags, usePermissions } from '@/shared/auth/me';
import { useSwitchLanguage } from '@/shared/auth/profile';
import { signOut } from '@/shared/auth/session';
import { supportedLanguages } from '@/shared/i18n/languages';
import { getShortcut } from '@/shared/shortcuts/catalog';
import { shortcutLabels } from '@/shared/shortcuts/keys';
import { useIsMac } from '@/shared/shortcuts/context';
import { setTheme } from '@/shared/theme/theme';
import { Dialog, DialogContent, DialogDescription, DialogTitle } from '@/shared/ui/dialog';
import { Kbd } from '@/shared/ui/misc';

const itemClass =
  'flex cursor-default items-center gap-3 rounded-md px-3 py-2 text-sm aria-selected:bg-accent aria-selected:text-accent-foreground [&_svg]:size-4 [&_svg]:text-muted-foreground';
const groupClass =
  '[&_[cmdk-group-heading]]:px-3 [&_[cmdk-group-heading]]:pt-3 [&_[cmdk-group-heading]]:pb-1 [&_[cmdk-group-heading]]:text-xs [&_[cmdk-group-heading]]:font-medium [&_[cmdk-group-heading]]:text-muted-foreground';

/** Paleta de comandos (Ctrl/⌘+K): búsqueda rápida de pantallas y acciones. */
export function CommandPalette({ open }: { open: boolean }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const isMac = useIsMac();
  const can = usePermissions();
  const isOn = useFlags();
  const switchLanguage = useSwitchLanguage();

  const run = (action: () => void) => {
    shell.setPalette(false);
    action();
  };

  const hint = (keys: string): ReactNode => (
    <span className="ml-auto flex gap-1" aria-hidden>
      {shortcutLabels(keys, isMac).map((combo, i) => (
        <Kbd key={i}>{combo.join('+')}</Kbd>
      ))}
    </span>
  );

  return (
    <Dialog open={open} onOpenChange={shell.setPalette}>
      <DialogContent className="overflow-hidden p-0" hideClose>
        <DialogTitle className="sr-only">{t('palette.title')}</DialogTitle>
        <DialogDescription className="sr-only">{t('palette.description')}</DialogDescription>
        <Command label={t('palette.title')} loop>
          <Command.Input
            placeholder={t('palette.placeholder')}
            className="h-12 w-full border-b border-border bg-transparent px-4 text-sm outline-none placeholder:text-muted-foreground"
          />
          <Command.List label={t('palette.results')} className="max-h-[60vh] overflow-y-auto p-2">
            <Command.Empty className="px-3 py-6 text-center text-sm text-muted-foreground">{t('palette.empty')}</Command.Empty>

            <Command.Group heading={t('palette.groups.navigation')} className={groupClass}>
              {visibleNavigation(can, isOn).flatMap((s) => s.items).map((item) => {
                const Icon = item.icon;
                return (
                  <Command.Item
                    key={item.id}
                    value={`nav:${item.id}`}
                    keywords={[t(item.labelKey), ...(item.keywordsKey ? t(item.keywordsKey).split(',') : [])]}
                    onSelect={() => run(() => void navigate({ to: item.to }))}
                    className={itemClass}
                  >
                    <Icon aria-hidden />
                    {t(item.labelKey)}
                    {item.shortcut ? hint(getShortcut(item.shortcut).keys) : null}
                  </Command.Item>
                );
              })}
            </Command.Group>

            <Command.Group heading={t('palette.groups.preferences')} className={groupClass}>
              {(
                [
                  ['light', Sun],
                  ['dark', Moon],
                  ['system', Monitor],
                ] as const
              ).map(([value, Icon]) => (
                <Command.Item
                  key={value}
                  value={`theme:${value}`}
                  keywords={[t('theme.label'), t(`theme.${value}`)]}
                  onSelect={() => run(() => setTheme(value))}
                  className={itemClass}
                >
                  <Icon aria-hidden />
                  {t('palette.themeTo', { theme: t(`theme.${value}`) })}
                </Command.Item>
              ))}
              {supportedLanguages.map((l) => (
                <Command.Item
                  key={l.code}
                  value={`lang:${l.code}`}
                  keywords={[t('language.label'), l.nativeName]}
                  onSelect={() => run(() => switchLanguage(l.code))}
                  className={itemClass}
                >
                  <Languages aria-hidden />
                  <span lang={l.code}>{l.nativeName}</span>
                </Command.Item>
              ))}
            </Command.Group>

            <Command.Group heading={t('palette.groups.help')} className={groupClass}>
              <Command.Item
                value="help:shortcuts"
                keywords={[t('shortcuts.title')]}
                onSelect={() => run(shell.openHelp)}
                className={itemClass}
              >
                <CircleHelp aria-hidden />
                {t('shortcuts.title')}
                {hint('?')}
              </Command.Item>
              <Command.Item
                value="auth:signout"
                keywords={[t('auth.signOut')]}
                onSelect={() => run(() => void signOut())}
                className={itemClass}
              >
                <LogOut aria-hidden />
                {t('auth.signOut')}
              </Command.Item>
            </Command.Group>
          </Command.List>
        </Command>
      </DialogContent>
    </Dialog>
  );
}
