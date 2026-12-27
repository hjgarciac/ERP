/**
 * Catálogo de atajos de teclado: fuente única para el manejador y para la pantalla de ayuda ("?").
 * Para añadir uno: declararlo aquí (con su clave de traducción en common:shortcuts.*) y enlazar su acción con
 * useShortcut(id, handler) en el componente que la implementa.
 */
export interface ShortcutDefinition {
  id: string;
  keys: string;
  group: 'general' | 'navigation' | 'table' | 'invoice';
  /** Clave en common.json. */
  descriptionKey: string;
  /** Se permite aunque el foco esté en un campo de texto. */
  allowInInputs?: boolean;
}

export const shortcutCatalog = [
  { id: 'palette.open', keys: 'mod+k', group: 'general', descriptionKey: 'shortcuts.items.paletteOpen', allowInInputs: true },
  { id: 'help.open', keys: '?', group: 'general', descriptionKey: 'shortcuts.items.helpOpen' },
  { id: 'sidebar.toggle', keys: 'mod+b', group: 'general', descriptionKey: 'shortcuts.items.sidebarToggle', allowInInputs: true },
  { id: 'nav.home', keys: 'g h', group: 'navigation', descriptionKey: 'shortcuts.items.navHome' },
  { id: 'nav.products', keys: 'g p', group: 'navigation', descriptionKey: 'shortcuts.items.navProducts' },
  { id: 'nav.settings', keys: 'g s', group: 'navigation', descriptionKey: 'shortcuts.items.navSettings' },
  { id: 'table.search', keys: '/', group: 'table', descriptionKey: 'shortcuts.items.tableSearch' },
  { id: 'table.next', keys: ']', group: 'table', descriptionKey: 'shortcuts.items.tableNext' },
  { id: 'table.previous', keys: '[', group: 'table', descriptionKey: 'shortcuts.items.tablePrevious' },
  { id: 'invoice.search', keys: 'f2', group: 'invoice', descriptionKey: 'shortcuts.items.invoiceSearch', allowInInputs: true },
  { id: 'invoice.issue', keys: 'mod+enter', group: 'invoice', descriptionKey: 'shortcuts.items.invoiceIssue', allowInInputs: true },
  { id: 'invoice.collect', keys: 'f4', group: 'invoice', descriptionKey: 'shortcuts.items.invoiceCollect', allowInInputs: true },
  // Los dos siguientes los atiende el campo de cantidad de cada línea; aquí solo se documentan.
  { id: 'invoice.more', keys: '+', group: 'invoice', descriptionKey: 'shortcuts.items.invoiceMore' },
  { id: 'invoice.less', keys: '-', group: 'invoice', descriptionKey: 'shortcuts.items.invoiceLess' },
  { id: 'invoice.remove', keys: 'delete', group: 'invoice', descriptionKey: 'shortcuts.items.invoiceRemove' },
] as const satisfies readonly ShortcutDefinition[];

export type ShortcutId = (typeof shortcutCatalog)[number]['id'];

export const shortcutGroups = ['general', 'navigation', 'table', 'invoice'] as const;

export function getShortcut(id: ShortcutId): ShortcutDefinition {
  const found = shortcutCatalog.find((s) => s.id === id);
  if (!found) throw new Error(`Atajo no declarado: ${id}`);
  return found;
}
