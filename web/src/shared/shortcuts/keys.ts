/**
 * Notación de atajos: combinaciones separadas por espacio forman una secuencia ("g h" = pulsar g y luego h).
 * Cada combinación: modificadores + tecla, unidos por "+": "mod+k", "shift+n", "?", "/", "[", "escape".
 * "mod" es Ctrl en Windows/Linux y ⌘ en macOS.
 */
export interface KeyCombo {
  key: string;
  mod: boolean;
  shift: boolean;
  alt: boolean;
}

export type KeySequence = KeyCombo[];

export function parseShortcut(notation: string): KeySequence {
  return notation
    .trim()
    .split(/\s+/)
    .map((combo) => {
      const parts = combo.toLowerCase().split('+');
      // "+" literal como tecla: "mod++"
      const key = combo === '+' || combo.endsWith('++') ? '+' : (parts[parts.length - 1] ?? '');
      const modifiers = new Set(parts.slice(0, -1));
      return { key, mod: modifiers.has('mod'), shift: modifiers.has('shift'), alt: modifiers.has('alt') };
    });
}

export interface KeyEventLike {
  key: string;
  ctrlKey: boolean;
  metaKey: boolean;
  shiftKey: boolean;
  altKey: boolean;
}

const isLetterOrDigit = (key: string) => /^[a-z0-9]$/.test(key);

export function matchesCombo(combo: KeyCombo, event: KeyEventLike, isMac: boolean): boolean {
  const key = event.key.toLowerCase();
  if (key !== combo.key) return false;
  const mod = isMac ? event.metaKey : event.ctrlKey;
  const otherMod = isMac ? event.ctrlKey : event.metaKey;
  if (mod !== combo.mod || otherMod || event.altKey !== combo.alt) return false;
  // Shift solo cuenta en letras, dígitos y teclas con nombre: "?" ya implica Shift en la mayoría de teclados.
  if ((isLetterOrDigit(combo.key) || combo.key.length > 1) && event.shiftKey !== combo.shift) return false;
  return true;
}

export function isMacPlatform(): boolean {
  return typeof navigator !== 'undefined' && /mac|iphone|ipad/i.test(navigator.userAgent);
}

const KEY_LABELS: Record<string, string> = {
  escape: 'Esc',
  enter: 'Enter',
  arrowup: '↑',
  arrowdown: '↓',
  arrowleft: '←',
  arrowright: '→',
  delete: 'Supr',
};

/** Teclas para mostrar en pantalla: [["Ctrl","K"]] o [["G"],["H"]] para secuencias. */
export function shortcutLabels(notation: string, isMac: boolean): string[][] {
  return parseShortcut(notation).map((c) => {
    const keys: string[] = [];
    if (c.mod) keys.push(isMac ? '⌘' : 'Ctrl');
    if (c.alt) keys.push(isMac ? '⌥' : 'Alt');
    if (c.shift) keys.push(isMac ? '⇧' : 'Shift');
    keys.push(KEY_LABELS[c.key] ?? c.key.toUpperCase());
    return keys;
  });
}

/** No disparar atajos de una tecla mientras se escribe en un campo. */
export function isTypingTarget(target: EventTarget | null): boolean {
  if (!(target instanceof HTMLElement)) return false;
  const tag = target.tagName;
  return target.isContentEditable || tag === 'INPUT' || tag === 'TEXTAREA' || tag === 'SELECT';
}
