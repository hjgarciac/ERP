import { createStore, useStore } from '@/shared/lib/createStore';
import { storage } from '@/shared/lib/storage';

export type ThemePreference = 'light' | 'dark' | 'system';
const KEY = 'erp.theme';

function readPreference(): ThemePreference {
  const saved = storage.get(KEY);
  return saved === 'light' || saved === 'dark' || saved === 'system' ? saved : 'system';
}

export const themeStore = createStore<ThemePreference>(readPreference());

function systemPrefersDark(): boolean {
  return typeof window.matchMedia === 'function' && window.matchMedia('(prefers-color-scheme: dark)').matches;
}

export function resolveTheme(preference: ThemePreference): 'light' | 'dark' {
  return preference === 'system' ? (systemPrefersDark() ? 'dark' : 'light') : preference;
}

export function applyTheme(preference: ThemePreference = themeStore.get()): void {
  const resolved = resolveTheme(preference);
  const root = document.documentElement;
  root.classList.toggle('dark', resolved === 'dark');
  root.style.colorScheme = resolved;
}

export function setTheme(preference: ThemePreference): void {
  storage.set(KEY, preference);
  themeStore.set(preference);
  applyTheme(preference);
}

/** Aplica el tema guardado y sigue los cambios del sistema operativo cuando la preferencia es "system". */
export function initTheme(): void {
  applyTheme();
  if (typeof window.matchMedia === 'function') {
    window.matchMedia('(prefers-color-scheme: dark)').addEventListener('change', () => {
      if (themeStore.get() === 'system') applyTheme('system');
    });
  }
}

export function useTheme(): ThemePreference {
  return useStore(themeStore);
}
