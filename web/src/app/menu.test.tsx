import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import type { CurrentIdentity } from '@/shared/auth/me';
import { menuKey, type MenuItem, type MenuShortcuts } from '@/shared/layout/menu';
import { shell } from '@/shared/layout/ui-state';
import { emptyCatalog, menuItem, mockApi, problem, renderApp, type Handler } from '@/test/app';

const me: CurrentIdentity = {
  userId: 'sub-1',
  tenantId: 't-1',
  username: 'ana@example.com',
  email: 'ana@example.com',
  displayName: 'Ana Pérez',
  language: 'es-CO',
  timeZone: 'America/Bogota',
  permissions: ['catalog.products.read'],
  modules: ['platform', 'identity', 'catalog'],
  features: [],
  flags: [],
};

const home = menuItem('platform.home', 'Inicio', '/', 'platform.general');
const products = menuItem('catalog.products', 'Artículos', '/catalog/products', 'catalog.section', ['sku']);
const settings = menuItem('platform.settings', 'Preferencias', '/settings', 'platform.account', ['ajustes']);
const full: MenuItem[] = [
  menuItem('platform.general', 'General', null),
  home,
  menuItem('catalog.section', 'Catálogo', null),
  products,
  menuItem('platform.account', 'Mi cuenta', null),
  settings,
];
const withoutCatalog = full.filter((item) => !item.code.startsWith('catalog.'));

/** Menú y atajos que se comportan como los de la Api. */
function menuRoutes(state: { items: MenuItem[]; shortcuts?: MenuShortcuts }): Record<string, Handler> {
  return {
    ...emptyCatalog,
    'GET /me/menu': () => [200, { items: state.items }],
    'GET /me/menu/shortcuts': () => [200, state.shortcuts ?? { favorites: [], recents: [] }],
  };
}

const sidebar = () => screen.findByRole('navigation', { name: 'Menú principal' });

describe('menú dinámico', () => {
  beforeEach(() => {
    shell.setHelp(false);
    shell.setPalette(false);
  });

  it('la barra lateral muestra los grupos y nombres que manda la Api, en su orden', async () => {
    mockApi(me, menuRoutes({ items: full }));
    renderApp('/settings');

    const nav = await sidebar();
    expect(await within(nav).findByRole('link', { name: 'Artículos' })).toHaveAttribute('href', '/catalog/products');
    expect(within(nav).getAllByRole('heading').map((h) => h.textContent)).toEqual(['General', 'Catálogo', 'Mi cuenta']);
    expect(within(nav).getByRole('link', { name: 'Preferencias' })).toHaveAttribute('aria-current', 'page');
  });

  it('un ítem anidado bajo otro grupo se muestra dentro de él', async () => {
    const items = [...full, menuItem('x.group', 'Integraciones', null, 'platform.account'), menuItem('x.page', 'Conexiones', '/x', 'x.group')];
    mockApi(me, menuRoutes({ items }));
    renderApp('/settings');

    const link = await within(await sidebar()).findByRole('link', { name: 'Conexiones' });
    expect(within(link.closest('ul')!.closest('li')!).getByText('Integraciones')).toBeInTheDocument();
  });

  it('si el menú no carga se puede reintentar', async () => {
    let calls = 0;
    mockApi(me, { ...menuRoutes({ items: full }), 'GET /me/menu': () => (++calls === 1 ? problem(500, 'server.error') : [200, { items: full }]) });
    renderApp('/settings');

    await userEvent.click(await within(await sidebar()).findByRole('button', { name: 'Reintentar' }));
    expect(await within(await sidebar()).findByRole('link', { name: 'Artículos' })).toBeInTheDocument();
  });

  it('un rol sin permiso no recibe el ítem ni puede abrir la ruta escribiendo la dirección', async () => {
    const calls = mockApi({ ...me, permissions: [] }, menuRoutes({ items: withoutCatalog }));
    renderApp('/catalog/products');

    expect(await screen.findByRole('alert')).toHaveTextContent('No tienes acceso a esta pantalla');
    const nav = await sidebar();
    expect(await within(nav).findByRole('link', { name: 'Preferencias' })).toBeInTheDocument();
    expect(within(nav).queryByRole('link', { name: 'Artículos' })).not.toBeInTheDocument();
    expect(screen.queryByRole('heading', { level: 1, name: 'Productos' })).not.toBeInTheDocument();
    expect(calls).not.toContainEqual(expect.stringMatching(/recents/));
  });

  it('con el módulo contratado pero la función apagada por un flag, la ruta tampoco abre', async () => {
    mockApi({ ...me, permissions: ['platform.usage.read'] }, menuRoutes({ items: withoutCatalog }));
    renderApp('/admin/usage');
    expect(await screen.findByRole('alert')).toHaveTextContent('No tienes acceso a esta pantalla');
  });

  it('si le acaban de dar el permiso, la ruta abre sin recargar la página', async () => {
    const identity = { ...me, permissions: [] as string[] };
    mockApi(identity, menuRoutes({ items: full }));
    const router = renderApp('/settings');
    const nav = await sidebar();
    await within(nav).findByRole('link', { name: 'Artículos' });

    identity.permissions = ['catalog.products.read'];
    await router.navigate({ to: '/catalog/products' });

    expect(await screen.findByRole('heading', { level: 1, name: 'Productos' })).toBeInTheDocument();
  });

  it('cambio de plan: al refrescarse, el menú y la paleta dejan de ofrecer el módulo', async () => {
    const state = { items: full, shortcuts: { favorites: ['catalog.products'], recents: [] } };
    mockApi(me, menuRoutes(state));
    const { queryClient } = renderApp('/settings').options.context;
    const nav = await sidebar();
    expect(await within(nav).findAllByRole('link', { name: 'Artículos' })).toHaveLength(2);

    state.items = withoutCatalog;
    await queryClient.invalidateQueries({ queryKey: menuKey });

    await waitFor(() => expect(within(nav).queryByRole('link', { name: 'Artículos' })).not.toBeInTheDocument());
    await userEvent.keyboard('{Control>}k{/Control}');
    const palette = await screen.findByRole('dialog', { name: 'Paleta de comandos' });
    expect(within(palette).getByRole('option', { name: /Preferencias/ })).toBeInTheDocument();
    expect(within(palette).queryByRole('option', { name: /Artículos/ })).not.toBeInTheDocument();
  });

  it('marca y quita favoritos al instante, y salen primero en la barra y en la paleta', async () => {
    const calls = mockApi(me, {
      ...menuRoutes({ items: full }),
      'PUT /me/menu/favorites/catalog.products': ({ key }) => (key ? [204] : [400]),
      'DELETE /me/menu/favorites/catalog.products': ({ key }) => (key ? [204] : [400]),
    });
    renderApp('/');
    const nav = await sidebar();
    const star = await within(nav).findByRole('button', { name: 'Artículos en favoritos' });
    await waitFor(() => expect(star).toBeEnabled());
    expect(star).toHaveAttribute('aria-pressed', 'false');
    await userEvent.click(star);

    await waitFor(() => expect(within(nav).getAllByRole('heading')[0]).toHaveTextContent('Favoritos'));
    expect(calls).toContain('PUT /me/menu/favorites/catalog.products');

    await userEvent.keyboard('{Control>}k{/Control}');
    const palette = await screen.findByRole('dialog', { name: 'Paleta de comandos' });
    expect(within(palette).getAllByRole('option')[0]).toHaveTextContent('Artículos');
    await userEvent.keyboard('{Escape}');

    await userEvent.click(within(nav).getAllByRole('button', { name: 'Artículos en favoritos', pressed: true })[0]!);
    await waitFor(() => expect(within(nav).queryByRole('heading', { name: 'Favoritos' })).not.toBeInTheDocument());
    expect(calls).toContain('DELETE /me/menu/favorites/catalog.products');
  });

  it('si no se pudo guardar el favorito, vuelve a como estaba', async () => {
    mockApi(me, { ...menuRoutes({ items: full }), 'PUT /me/menu/favorites/catalog.products': () => problem(404, 'platform.menu.item_not_found') });
    renderApp('/');
    const nav = await sidebar();
    const star = await within(nav).findByRole('button', { name: 'Artículos en favoritos' });
    await waitFor(() => expect(star).toBeEnabled());
    await userEvent.click(star);

    await waitFor(() => expect(star).toHaveAttribute('aria-pressed', 'false'));
    expect(within(nav).queryByRole('heading', { name: 'Favoritos' })).not.toBeInTheDocument();
  });

  it('anota cada pantalla abierta una sola vez, aunque falle, y la paleta la ofrece en recientes', async () => {
    const calls = mockApi(me, {
      ...menuRoutes({ items: full }),
      'PUT /me/menu/recents/platform.settings': () => problem(404, 'platform.menu.item_not_found'),
    });
    const router = renderApp('/settings');
    await waitFor(() => expect(calls).toContain('PUT /me/menu/recents/platform.settings'));

    await router.navigate({ to: '/catalog/products' });
    await waitFor(() => expect(calls).toContain('PUT /me/menu/recents/catalog.products'));
    await router.navigate({ to: '/' });
    await screen.findByRole('heading', { level: 1, name: /Hola/ });

    expect(calls.filter((c) => c.startsWith('PUT '))).toEqual([
      'PUT /me/menu/recents/platform.settings',
      'PUT /me/menu/recents/catalog.products',
    ]);
    await userEvent.keyboard('{Control>}k{/Control}');
    const palette = await screen.findByRole('dialog', { name: 'Paleta de comandos' });
    const recents = within(palette).getByRole('group', { name: 'Recientes' });
    expect(within(recents).getByRole('option', { name: /Artículos/ })).toBeInTheDocument();
  });
});
