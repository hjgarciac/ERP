import { useEffect, useMemo, useRef, type ReactNode } from 'react';
import { getShortcut, type ShortcutId } from './catalog';
import { ShortcutsContext, type ShortcutHandler as Handler, type ShortcutRegistry as Registry } from './context';
import { isMacPlatform, isTypingTarget, matchesCombo, parseShortcut, type KeySequence } from './keys';

const SEQUENCE_TIMEOUT_MS = 1000;

/**
 * Un único listener de teclado para toda la app. Los componentes enlazan acciones con useShortcut; si varios
 * registran el mismo atajo gana el último montado (p. ej. la tabla visible).
 */
export function ShortcutsProvider({ children }: { children: ReactNode }) {
  const handlers = useRef(new Map<ShortcutId, Handler[]>());
  const pending = useRef<{ id: ShortcutId; sequence: KeySequence; index: number }[]>([]);
  const timer = useRef<number | undefined>(undefined);
  const isMac = useMemo(() => isMacPlatform(), []);

  useEffect(() => {
    const onKeyDown = (event: KeyboardEvent) => {
      if (event.defaultPrevented || event.isComposing || event.repeat) return;
      const typing = isTypingTarget(event.target);

      // 1) Continuar secuencias en curso ("g" ya pulsada → "h").
      const continuing = pending.current;
      pending.current = [];
      window.clearTimeout(timer.current);
      for (const p of continuing) {
        const combo = p.sequence[p.index];
        if (combo && matchesCombo(combo, event, isMac)) {
          if (p.index === p.sequence.length - 1) {
            fire(p.id, event);
            return;
          }
          pending.current.push({ ...p, index: p.index + 1 });
        }
      }
      if (pending.current.length > 0) {
        timer.current = window.setTimeout(() => (pending.current = []), SEQUENCE_TIMEOUT_MS);
        return;
      }

      // 2) Iniciar atajos registrados.
      for (const id of handlers.current.keys()) {
        const definition = getShortcut(id);
        if (typing && !definition.allowInInputs) continue;
        const sequence = parseShortcut(definition.keys);
        const first = sequence[0];
        if (!first || !matchesCombo(first, event, isMac)) continue;
        if (sequence.length === 1) {
          fire(id, event);
          return;
        }
        pending.current.push({ id, sequence, index: 1 });
      }
      if (pending.current.length > 0) {
        timer.current = window.setTimeout(() => (pending.current = []), SEQUENCE_TIMEOUT_MS);
      }
    };

    const fire = (id: ShortcutId, event: KeyboardEvent) => {
      const list = handlers.current.get(id);
      const handler = list?.[list.length - 1];
      if (!handler) return;
      event.preventDefault();
      handler(event);
    };

    window.addEventListener('keydown', onKeyDown);
    return () => {
      window.removeEventListener('keydown', onKeyDown);
      window.clearTimeout(timer.current);
    };
  }, [isMac]);

  const registry = useMemo<Registry>(
    () => ({
      isMac,
      register: (id, handler) => {
        const list = handlers.current.get(id) ?? [];
        handlers.current.set(id, [...list, handler]);
        return () => {
          const current = handlers.current.get(id) ?? [];
          const next = current.filter((h) => h !== handler);
          if (next.length) handlers.current.set(id, next);
          else handlers.current.delete(id);
        };
      },
    }),
    [isMac],
  );

  return <ShortcutsContext.Provider value={registry}>{children}</ShortcutsContext.Provider>;
}

