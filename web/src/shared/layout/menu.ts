import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useMemo } from 'react';
import { useTranslation } from 'react-i18next';
import { api, idempotencyHeaders, unwrap } from '@/shared/api/client';
import type { components } from '@/shared/api/schema.gen';
import { useIdempotentMutation } from '@/shared/api/useIdempotentMutation';
import type { ShortcutId } from '@/shared/shortcuts/catalog';

export type MenuItem = components['schemas']['MenuItemResponse'];
export type MenuShortcuts = components['schemas']['MenuShortcutsResponse'];
/** Ítem que abre una pantalla; los demás solo agrupan. */
export type MenuPage = MenuItem & { route: string };

/** Menú y atajos: se descartan juntos. */
export const menuKey = ['menu'] as const;
const shortcutsKey = [...menuKey, 'shortcuts'] as const;

const RECENT_LIMIT = 8;
/** Con la ventana siempre a la vista, para notar un cambio de plan o de rol hecho por otra persona. */
const REFRESH_MS = 5 * 60_000;

const keyboardShortcuts: Readonly<Record<string, ShortcutId>> = {
  '/': 'nav.home',
  '/catalog/products': 'nav.products',
  '/settings': 'nav.settings',
};

/** Atajo de teclado que abre la misma pantalla, si lo hay. */
export const shortcutOf = (route: string): ShortcutId | undefined => keyboardShortcuts[route];

const isPage = (item: MenuItem): item is MenuPage => item.route !== null;

/**
 * Menú del usuario (GET /api/v1/me/menu): ya filtrado por plan, permisos y flags, traducido y en orden. Aquí no se decide nada
 * de eso; quien autoriza cada pantalla es la guarda de su ruta y, en última instancia, la Api.
 */
export function useMenu() {
  const { i18n } = useTranslation();
  return useQuery({
    queryKey: [...menuKey, 'items', i18n.language],
    queryFn: async ({ signal }): Promise<MenuItem[]> => (await unwrap(api.GET('/api/v1/me/menu', { signal }))).items,
    // Al cambiar de idioma, el menú anterior sigue a la vista hasta que llega el nuevo.
    placeholderData: (previous) => previous,
    refetchInterval: REFRESH_MS,
    meta: { suppressErrorToast: true },
  });
}

function useShortcuts() {
  return useQuery({
    queryKey: shortcutsKey,
    queryFn: ({ signal }) => unwrap(api.GET('/api/v1/me/menu/shortcuts', { signal })),
    // Sin atajos el menú sigue sirviendo.
    meta: { suppressErrorToast: true },
  });
}

/** Favoritos y recientes del usuario que siguen en su menú. */
export function useMenuShortcuts(): { favorites: MenuPage[]; recents: MenuPage[]; isReady: boolean } {
  const items = useMenu().data;
  const shortcuts = useShortcuts().data;
  return useMemo(() => {
    const pages = new Map((items ?? []).filter(isPage).map((page) => [page.code, page]));
    const resolve = (codes: readonly string[] = []) => codes.flatMap((code) => pages.get(code) ?? []);
    return {
      favorites: resolve(shortcuts?.favorites),
      recents: resolve(shortcuts?.recents),
      isReady: items !== undefined && shortcuts !== undefined,
    };
  }, [items, shortcuts]);
}

/** Aplica el cambio a la vista antes de que responda la Api; si falla, se vuelve a lo que ella tenga. */
function useShortcutUpdate() {
  const queryClient = useQueryClient();
  return {
    apply: async (change: (current: MenuShortcuts) => MenuShortcuts) => {
      await queryClient.cancelQueries({ queryKey: shortcutsKey });
      queryClient.setQueryData<MenuShortcuts>(shortcutsKey, (current) => current && change(current));
    },
    undo: () => queryClient.invalidateQueries({ queryKey: shortcutsKey }),
  };
}

export function useToggleFavorite() {
  const { apply, undo } = useShortcutUpdate();
  return useIdempotentMutation({
    mutationFn: ({ code, favorite }: { code: string; favorite: boolean }, key) => {
      const request = { params: { path: { code } }, headers: idempotencyHeaders(key) };
      return favorite
        ? unwrap(api.PUT('/api/v1/me/menu/favorites/{code}', request))
        : unwrap(api.DELETE('/api/v1/me/menu/favorites/{code}', request));
    },
    onMutate: ({ code, favorite }) =>
      apply((current) => {
        const others = current.favorites.filter((c) => c !== code);
        return { ...current, favorites: favorite ? [...others, code] : others };
      }),
    onError: undo,
  });
}

export function useRecordOpened() {
  const { apply, undo } = useShortcutUpdate();
  return useIdempotentMutation({
    mutationFn: ({ code }: { code: string }, key) =>
      unwrap(api.PUT('/api/v1/me/menu/recents/{code}', { params: { path: { code } }, headers: idempotencyHeaders(key) })),
    onMutate: ({ code }) =>
      apply((current) => ({ ...current, recents: [code, ...current.recents.filter((c) => c !== code)].slice(0, RECENT_LIMIT) })),
    onError: undo,
    // Nadie pidió guardarlo: si falla no se molesta a quien navega.
    meta: { suppressErrorToast: true },
  });
}

/** Ítem del menú al que pertenece una dirección: el de la ruta más larga que la contiene (un detalle cuenta como su lista). */
export function pageAt(items: readonly MenuItem[], pathname: string): MenuPage | undefined {
  return items
    .filter(isPage)
    .filter(({ route }) => pathname === route || (route !== '/' && pathname.startsWith(`${route}/`)))
    .sort((a, b) => b.route.length - a.route.length)[0];
}

/** Las pantallas del menú con el nombre del grupo que las contiene. */
export function pagesOf(items: readonly MenuItem[]): { page: MenuPage; group: string | undefined }[] {
  const labels = new Map(items.map((item) => [item.code, item.label]));
  return items.filter(isPage).map((page) => ({ page, group: page.parentCode === null ? undefined : labels.get(page.parentCode) }));
}
