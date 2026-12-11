import { createStore } from '@/shared/lib/createStore';

/** Estado de la carcasa: paleta de comandos, ayuda de atajos y barra lateral. */
export const shellStore = createStore({
  paletteOpen: false,
  helpOpen: false,
  /** Pantallas pequeñas: menú superpuesto abierto. */
  sidebarOpen: false,
  /** Escritorio: menú contraído. */
  sidebarCollapsed: false,
});

const isDesktop = () => typeof window.matchMedia === 'function' && window.matchMedia('(min-width: 1024px)').matches;

export const shell = {
  openPalette: () => shellStore.set((s) => ({ ...s, paletteOpen: true, helpOpen: false })),
  setPalette: (open: boolean) => shellStore.set((s) => ({ ...s, paletteOpen: open })),
  openHelp: () => shellStore.set((s) => ({ ...s, helpOpen: true, paletteOpen: false })),
  setHelp: (open: boolean) => shellStore.set((s) => ({ ...s, helpOpen: open })),
  setSidebar: (open: boolean) => shellStore.set((s) => ({ ...s, sidebarOpen: open })),
  toggleSidebar: () =>
    shellStore.set((s) =>
      isDesktop() ? { ...s, sidebarCollapsed: !s.sidebarCollapsed } : { ...s, sidebarOpen: !s.sidebarOpen },
    ),
};
