import { matchesCombo, parseShortcut, shortcutLabels, type KeyEventLike } from './keys';

const ev = (key: string, mods: Partial<KeyEventLike> = {}): KeyEventLike => ({
  key,
  ctrlKey: false,
  metaKey: false,
  shiftKey: false,
  altKey: false,
  ...mods,
});

describe('parseShortcut', () => {
  it('interpreta combinaciones y secuencias', () => {
    expect(parseShortcut('mod+k')).toEqual([{ key: 'k', mod: true, shift: false, alt: false }]);
    expect(parseShortcut('g h').map((c) => c.key)).toEqual(['g', 'h']);
  });
});

describe('matchesCombo', () => {
  const [modK] = parseShortcut('mod+k');
  const [question] = parseShortcut('?');

  it('mod es Ctrl en Windows/Linux y ⌘ en macOS', () => {
    expect(matchesCombo(modK!, ev('k', { ctrlKey: true }), false)).toBe(true);
    expect(matchesCombo(modK!, ev('k', { metaKey: true }), false)).toBe(false);
    expect(matchesCombo(modK!, ev('k', { metaKey: true }), true)).toBe(true);
    expect(matchesCombo(modK!, ev('k', { ctrlKey: true }), true)).toBe(false);
  });

  it('no dispara sin el modificador ni con modificadores de más', () => {
    expect(matchesCombo(modK!, ev('k'), false)).toBe(false);
    expect(matchesCombo(modK!, ev('k', { ctrlKey: true, altKey: true }), false)).toBe(false);
    expect(matchesCombo(modK!, ev('K', { ctrlKey: true, shiftKey: true }), false)).toBe(false);
  });

  it('los símbolos ignoran Shift ("?" se escribe con Shift)', () => {
    expect(matchesCombo(question!, ev('?', { shiftKey: true }), false)).toBe(true);
  });
});

describe('shortcutLabels', () => {
  it('muestra las teclas según la plataforma', () => {
    expect(shortcutLabels('mod+k', false)).toEqual([['Ctrl', 'K']]);
    expect(shortcutLabels('mod+k', true)).toEqual([['⌘', 'K']]);
    expect(shortcutLabels('g h', false)).toEqual([['G'], ['H']]);
  });
});
