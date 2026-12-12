import { Gauge, House, KeyRound, MonitorSmartphone, Package, Settings, ShieldCheck, SlidersHorizontal, UserRound, Users, type LucideIcon } from 'lucide-react';
import type { ShortcutId } from '@/shared/shortcuts/catalog';

/**
 * Menú principal. Estático por ahora: P10 lo construirá desde la Api según derechos del plan y alcance. Las entradas con
 * `permission` (modulo.recurso.accion) solo se muestran a quien lo tiene, y las que llevan `flag`, si está encendido.
 */
export interface NavItem {
  id: string;
  /** Clave en common.json. */
  labelKey: string;
  to: '/' | '/catalog/products' | '/settings' | '/admin/users' | '/admin/roles' | '/admin/security' | '/admin/parameters' | '/admin/usage' | '/account/profile' | '/account/sessions';
  icon: LucideIcon;
  shortcut?: ShortcutId;
  permission?: string;
  /** Interruptor técnico: apagado, la función no existe para el tenant. */
  flag?: string;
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
        // Datos de demostración, sin Api: el módulo de catálogo añadirá permission: 'catalog.products.read'.
        keywordsKey: 'nav.keywords.products',
      },
    ],
  },
  {
    id: 'admin',
    labelKey: 'nav.sections.admin',
    items: [
      {
        id: 'users',
        labelKey: 'nav.users',
        to: '/admin/users',
        icon: Users,
        permission: 'identity.users.read',
        keywordsKey: 'nav.keywords.users',
      },
      {
        id: 'roles',
        labelKey: 'nav.roles',
        to: '/admin/roles',
        icon: KeyRound,
        permission: 'identity.roles.read',
        keywordsKey: 'nav.keywords.roles',
      },
      {
        id: 'security',
        labelKey: 'nav.security',
        to: '/admin/security',
        icon: ShieldCheck,
        permission: 'identity.policy.read',
        keywordsKey: 'nav.keywords.security',
      },
      {
        id: 'parameters',
        labelKey: 'nav.parameters',
        to: '/admin/parameters',
        icon: SlidersHorizontal,
        permission: 'platform.parameters.read',
        keywordsKey: 'nav.keywords.parameters',
      },
      {
        id: 'usage',
        labelKey: 'nav.usage',
        to: '/admin/usage',
        icon: Gauge,
        permission: 'platform.usage.read',
        flag: 'platform.tenant_usage',
        keywordsKey: 'nav.keywords.usage',
      },
    ],
  },
  {
    id: 'account',
    labelKey: 'nav.sections.account',
    items: [
      { id: 'profile', labelKey: 'nav.profile', to: '/account/profile', icon: UserRound, keywordsKey: 'nav.keywords.profile' },
      { id: 'sessions', labelKey: 'nav.sessions', to: '/account/sessions', icon: MonitorSmartphone, keywordsKey: 'nav.keywords.sessions' },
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

/** Menú que ve el usuario, sin secciones vacías. */
export function visibleNavigation(
  can: (permission: string | undefined) => boolean,
  isOn: (flag: string | undefined) => boolean,
): NavSection[] {
  return navigation
    .map((section) => ({ ...section, items: section.items.filter((item) => can(item.permission) && isOn(item.flag)) }))
    .filter((section) => section.items.length > 0);
}
