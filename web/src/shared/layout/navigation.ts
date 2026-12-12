import { House, Package, Settings, type LucideIcon } from 'lucide-react';
import type { ShortcutId } from '@/shared/shortcuts/catalog';

/**
 * Menú principal. Estático por ahora: P10 lo construirá desde la Api según permisos (modulo.recurso.accion),
 * derechos del plan y alcance. Mantener `permission` para ese filtrado.
 */
export interface NavItem {
  id: string;
  /** Clave en common.json. */
  labelKey: string;
  to: '/' | '/catalog/products' | '/settings';
  icon: LucideIcon;
  shortcut?: ShortcutId;
  permission?: string;
  /** Palabras extra para la paleta de comandos (claves de traducción). */
  keywordsKey?: string;
}

export interface NavSection {
  id: string;
  labelKey: string;
  items: NavItem[];
}

export const navigation: NavSection[] = [
  {
    id: 'general',
    labelKey: 'nav.sections.general',
    items: [{ id: 'home', labelKey: 'nav.home', to: '/', icon: House, shortcut: 'nav.home' }],
  },
  {
    id: 'catalog',
    labelKey: 'nav.sections.catalog',
    items: [
      {
        id: 'products',
        labelKey: 'nav.products',
        to: '/catalog/products',
        icon: Package,
        shortcut: 'nav.products',
        permission: 'catalog.products.read',
        keywordsKey: 'nav.keywords.products',
      },
    ],
  },
  {
    id: 'admin',
    labelKey: 'nav.sections.admin',
    items: [
      {
        id: 'settings',
        labelKey: 'nav.settings',
        to: '/settings',
        icon: Settings,
        shortcut: 'nav.settings',
        keywordsKey: 'nav.keywords.settings',
      },
    ],
  },
];

export const navItems: NavItem[] = navigation.flatMap((s) => s.items);
