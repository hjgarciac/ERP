import {
  Boxes,
  Building,
  Circle,
  CircleCheck,
  ClipboardList,
  Coins,
  Contact,
  FileMinus,
  FilePlus,
  FileText,
  FileSpreadsheet,
  Gauge,
  Hash,
  House,
  KeyRound,
  LayoutGrid,
  ListTree,
  MonitorSmartphone,
  Package,
  PackageOpen,

  Ruler,
  ScanLine,
  Settings,
  ShieldCheck,
  ShoppingCart,
  SlidersHorizontal,
  Tags,
  TrendingUp,
  Truck,
  UserRound,
  Users,
  Warehouse,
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
  boxes: Boxes,
  building: Building,
  'check-circle': CircleCheck,
  'clipboard-list': ClipboardList,
  coins: Coins,
  contact: Contact,
  'file-spreadsheet': FileSpreadsheet,
  gauge: Gauge,
  hash: Hash,
  house: House,
  'key-round': KeyRound,
  'layout-grid': LayoutGrid,
  'list-tree': ListTree,
  'monitor-smartphone': MonitorSmartphone,
  'file-minus': FileMinus,
  'file-plus': FilePlus,
  'file-text': FileText,
  package: Package,
  'package-open': PackageOpen,
  ruler: Ruler,
  settings: Settings,
  'scan-line': ScanLine,
  'shield-check': ShieldCheck,
  'shopping-cart': ShoppingCart,
  'sliders-horizontal': SlidersHorizontal,
  tags: Tags,
  'trending-up': TrendingUp,
  truck: Truck,
  'user-round': UserRound,
  users: Users,
  warehouse: Warehouse,
  workflow: Workflow,
};

/** Icono decorativo de un ítem. Uno que aún no está en la lista se muestra como un círculo: el ítem sigue funcionando. */
export function MenuIcon({ name, ...props }: Omit<LucideProps, 'name'> & { name: string }) {
  return createElement(icons[name] ?? Circle, { ...props, 'aria-hidden': true });
}
