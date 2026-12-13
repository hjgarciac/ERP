import type { MenuSetting } from './api';

/** Cambios aún sin guardar. El orden entre hermanos es el de la lista. */
export type MenuDraft = readonly MenuSetting[];

export const siblingsOf = (draft: MenuDraft, parentCode: string | null): MenuSetting[] =>
  draft.filter((item) => item.parentCode === parentCode);

/** Pone un ítem en el lugar de otro de su mismo grupo; entre grupos distintos no hace nada. */
export function moveTo(draft: MenuDraft, code: string, targetCode: string): MenuDraft {
  const from = draft.findIndex((item) => item.code === code);
  const to = draft.findIndex((item) => item.code === targetCode);
  const moved = draft[from];
  if (!moved || from === to || draft[to]?.parentCode !== moved.parentCode) return draft;
  const rest = draft.filter((item) => item !== moved);
  // Sin el movido, la posición del otro ya queda justo antes (al subir) o justo después (al bajar).
  return [...rest.slice(0, to), moved, ...rest.slice(to)];
}

export const change = (draft: MenuDraft, code: string, patch: Partial<Pick<MenuSetting, 'hidden' | 'label'>>): MenuDraft =>
  draft.map((item) => (item.code === code ? { ...item, ...patch } : item));

/** El menú como lo entregan los módulos: sin reordenar, ocultar ni renombrar nada. */
export const toDefaults = (draft: MenuDraft): MenuDraft =>
  [...draft]
    .sort((a, b) => Number(a.defaultPosition) - Number(b.defaultPosition))
    .map((item) => ({ ...item, hidden: false, label: null }));

/** Lo que se envía: todos los ítems, cada grupo con los suyos juntos. Sirve también para saber si algo cambió. */
export function toRequest(draft: MenuDraft, parentCode: string | null = null): { code: string; hidden: boolean; label: string | null }[] {
  return siblingsOf(draft, parentCode).flatMap((item) => [
    { code: item.code, hidden: item.hidden, label: item.label?.trim() || null },
    ...toRequest(draft, item.code),
  ]);
}
