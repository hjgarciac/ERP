import {
  Building,
  Circle,
  Coins,
  Gauge,
  House,
  KeyRound,
  LayoutGrid,
  ListTree,
  MonitorSmartphone,
  Package,
  Settings,
  ShieldCheck,
  SlidersHorizontal,
  TrendingUp,
  UserRound,
  Users,
  Workflow,
  type LucideIcon,
  type LucideProps,
} from 'lucide-react';
import { createElement } from 'react';

/**
 * Iconos que usan los módulos al declarar sus ítems de menú, por su nombre en Lucide. Se listan uno a uno para no descargar
 * la librería completa.
 */
const icons: Readonly<Record<string, LucideIcon>> = {
  building: Building,
  coins: Coins,
  gauge: Gauge,
  house: House,
  'key-round': KeyRound,
  'layout-grid': LayoutGrid,
  'list-tree': ListTree,
  'monitor-smartphone': MonitorSmartphone,
  package: Package,
  settings: Settings,
  'shield-check': ShieldCheck,
  'sliders-horizontal': SlidersHorizontal,
  'trending-up': TrendingUp,
  'user-round': UserRound,
  users: Users,
  workflow: Workflow,
};

/** Icono decorativo de un ítem. Uno que aún no está en la lista se muestra como un círculo: el ítem sigue funcionando. */
export function MenuIcon({ name, ...props }: Omit<LucideProps, 'name'> & { name: string }) {
  return createElement(icons[name] ?? Circle, { ...props, 'aria-hidden': true });
}
