import { createContext, useContext, useEffect, useRef } from 'react';
import type { ShortcutId } from './catalog';

export type ShortcutHandler = (event: KeyboardEvent) => void;

export interface ShortcutRegistry {
  register: (id: ShortcutId, handler: ShortcutHandler) => () => void;
  isMac: boolean;
}

export const ShortcutsContext = createContext<ShortcutRegistry | null>(null);

function useRegistry(): ShortcutRegistry {
  const registry = useContext(ShortcutsContext);
  if (!registry) throw new Error('useShortcut requiere <ShortcutsProvider>.');
  return registry;
}

/** Enlaza una acción a un atajo del catálogo mientras el componente esté montado (y enabled). */
export function useShortcut(id: ShortcutId, handler: ShortcutHandler, enabled = true): void {
  const { register } = useRegistry();
  const latest = useRef(handler);
  useEffect(() => {
    latest.current = handler;
  });
  useEffect(() => {
    if (!enabled) return;
    return register(id, (event) => latest.current(event));
  }, [id, enabled, register]);
}

export function useIsMac(): boolean {
  return useRegistry().isMac;
}
