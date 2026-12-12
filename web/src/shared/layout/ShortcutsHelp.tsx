import { useTranslation } from 'react-i18next';
import { shell } from './ui-state';
import { shortcutCatalog, shortcutGroups } from '@/shared/shortcuts/catalog';
import { shortcutLabels } from '@/shared/shortcuts/keys';
import { useIsMac } from '@/shared/shortcuts/context';
import { Dialog, DialogContent, DialogDescription, DialogTitle } from '@/shared/ui/dialog';
import { Kbd } from '@/shared/ui/misc';

/** Pantalla de ayuda de atajos ("?"), generada desde el catálogo: siempre coincide con lo que está enlazado. */
export function ShortcutsHelp({ open }: { open: boolean }) {
  const { t } = useTranslation();
  const isMac = useIsMac();
  return (
    <Dialog open={open} onOpenChange={shell.setHelp}>
      <DialogContent className="max-w-2xl">
        <DialogTitle>{t('shortcuts.title')}</DialogTitle>
        <DialogDescription>{t('shortcuts.description')}</DialogDescription>
        <div className="mt-4 grid gap-6 sm:grid-cols-2">
          {shortcutGroups.map((group) => (
            <section key={group} aria-labelledby={`shortcuts-${group}`}>
              <h3 id={`shortcuts-${group}`} className="mb-2 text-sm font-semibold">
                {t(`shortcuts.groups.${group}`)}
              </h3>
              <dl className="space-y-1.5">
                {shortcutCatalog
                  .filter((s) => s.group === group)
                  .map((s) => (
                    <div key={s.id} className="flex items-center justify-between gap-4 text-sm">
                      <dt>{t(s.descriptionKey)}</dt>
                      <dd className="flex items-center gap-1">
                        {shortcutLabels(s.keys, isMac).map((combo, i) => (
                          <span key={i} className="flex items-center gap-1">
                            {i > 0 ? <span className="text-xs text-muted-foreground">{t('shortcuts.then')}</span> : null}
                            {combo.map((k) => (
                              <Kbd key={k}>{k}</Kbd>
                            ))}
                          </span>
                        ))}
                      </dd>
                    </div>
                  ))}
              </dl>
            </section>
          ))}
        </div>
        <p className="mt-6 text-xs text-muted-foreground">{t('shortcuts.footer')}</p>
      </DialogContent>
    </Dialog>
  );
}
