import { createMemoryHistory, RouterProvider } from '@tanstack/react-router';
import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { User } from 'oidc-client-ts';
import { AuthContext, type AuthContextProps } from 'react-oidc-context';
import { createAppRouter } from './router';
import type { CurrentIdentity } from '@/shared/auth/me';
import { setOrgSelection, type OrgContext } from '@/shared/layout/org';
import { shell } from '@/shared/layout/ui-state';
import { emptyCatalog, menuItem, mockApi } from '@/test/app';
import { createTestQueryClient, renderWithProviders } from '@/test/render';

const user = new User({
  access_token: 'token',
  token_type: 'Bearer',
  profile: {
    sub: 'u-1',
    iss: 'http://localhost:8080/realms/erp',
    aud: 'erp-web',
    exp: 0,
    iat: 0,
    given_name: 'Dev',
    family_name: 'Local',
    email: 'dev@example.com',
  },
});

const me: CurrentIdentity = {
  userId: 'u-1',
  tenantId: 't-1',
  username: 'dev',
  email: 'dev@example.com',
  displayName: 'Dev Local',
  language: 'es-CO',
  timeZone: 'America/Bogota',
  permissions: ['catalog.products.read'],
  modules: ['platform', 'catalog'],
  features: [],
  flags: [],
};

const menu = [
  menuItem('platform.home', 'Inicio', '/'),
  menuItem('catalog.products', 'Productos', '/catalog/products', null, ['artículos']),
  menuItem('platform.settings', 'Preferencias', '/settings', null, ['ajustes']),
];

const branch = (id: string, companyId: string, name: string, isActive = true) => ({
  id,
  companyId,
  code: id,
  name,
  timeZone: 'America/Bogota',
  isActive,
});

const organization: OrgContext = {
  companies: [
    { id: 'c-1', legalName: 'Empresa Uno', baseCurrency: 'COP', isActive: true },
    { id: 'c-2', legalName: 'Empresa Dos', baseCurrency: 'USD', isActive: true },
    { id: 'c-3', legalName: 'Empresa Cerrada', baseCurrency: 'USD', isActive: false },
  ],
  branches: [branch('b-1', 'c-1', 'Norte'), branch('b-2', 'c-1', 'Sur'), branch('b-3', 'c-1', 'Antigua', false)],
  warehouses: [],
};

function renderApp(path: string, isAuthenticated: boolean) {
  const queryClient = createTestQueryClient();
  const auth = { isAuthenticated, isLoading: false, user: isAuthenticated ? user : null } as unknown as AuthContextProps;
  const router = createAppRouter({ auth: { isAuthenticated }, queryClient }, createMemoryHistory({ initialEntries: [path] }));
  renderWithProviders(
    <AuthContext.Provider value={auth}>
      <RouterProvider router={router} />
    </AuthContext.Provider>,
    queryClient,
  );
  return router;
}

describe('carcasa de la aplicación', () => {
  // El estado de la carcasa es global (módulo): se limpia entre pruebas.
  beforeEach(() => {
    mockApi(me, {
      'GET /me/menu': () => [200, { items: menu }],
      'GET /organization/context': () => [200, organization],
      ...emptyCatalog,
    });
    shell.setHelp(false);
    shell.setPalette(false);
  });

  it('sin sesión, una ruta protegida lleva a /login conservando a dónde volver', async () => {
    const router = renderApp('/settings?tab=1', false);
    expect(await screen.findByRole('button', { name: 'Iniciar sesión' })).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/login');
    expect(router.state.location.search).toEqual({ returnTo: '/settings?tab=1' });
  });

  it('con sesión muestra menú lateral, cabecera con empresa/sucursal, usuario y la pantalla pedida', async () => {
    renderApp('/settings', true);
    const nav = await screen.findByRole('navigation', { name: 'Menú principal' });
    expect(await within(nav).findByRole('link', { name: /preferencias/i })).toHaveAttribute('aria-current', 'page');
    expect(within(nav).getByRole('link', { name: /productos/i })).toBeInTheDocument();
    expect(await screen.findByRole('button', { name: /empresa y sucursal: empresa uno, norte/i })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Menú de usuario de Dev Local' })).toBeInTheDocument();
    expect(screen.getByRole('heading', { level: 1, name: 'Preferencias' })).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Saltar al contenido' })).toHaveAttribute('href', '#main');
  });

  it('el selector ofrece solo las empresas y sucursales activas y recuerda la elegida', async () => {
    renderApp('/settings', true);
    const user = userEvent.setup();
    await user.click(await screen.findByRole('button', { name: /empresa y sucursal/i }));
    expect(screen.getAllByRole('menuitemradio').map((item) => item.textContent)).toEqual(['Norte', 'Sur', 'Sin sucursales']);

    await user.click(screen.getByRole('menuitemradio', { name: 'Sur' }));
    expect(await screen.findByRole('button', { name: /empresa uno, sur/i })).toBeInTheDocument();
    expect(JSON.parse(localStorage.getItem('erp.org') ?? 'null')).toEqual({ companyId: 'c-1', branchId: 'b-2' });
    setOrgSelection({ companyId: 'c-1', branchId: 'b-1' });
  });

  it('Ctrl+K abre la paleta y navega a la pantalla elegida', async () => {
    const router = renderApp('/settings', true);
    await screen.findByRole('link', { name: 'Productos' });
    await userEvent.keyboard('{Control>}k{/Control}');
    const palette = await screen.findByRole('dialog', { name: 'Paleta de comandos' });
    await userEvent.type(within(palette).getByRole('combobox'), 'artículos');
    await userEvent.keyboard('{Enter}');
    await waitFor(() => expect(router.state.location.pathname).toBe('/catalog/products'));
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  });

  it('la paleta anuncia sus resultados en el idioma activo y encuentra Preferencias por "ajustes"', async () => {
    const router = renderApp('/', true);
    await screen.findByRole('link', { name: 'Productos' });
    await userEvent.keyboard('{Control>}k{/Control}');
    const palette = await screen.findByRole('dialog', { name: 'Paleta de comandos' });
    expect(within(palette).getByRole('listbox', { name: 'Resultados' })).toBeInTheDocument();
    await userEvent.type(within(palette).getByRole('combobox'), 'ajustes');
    await userEvent.keyboard('{Enter}');
    await waitFor(() => expect(router.state.location.pathname).toBe('/settings'));
  });

  it('"?" abre la ayuda de atajos generada desde el catálogo', async () => {
    renderApp('/settings', true);
    await screen.findByRole('navigation', { name: 'Menú principal' });
    await userEvent.keyboard('?');
    const help = await screen.findByRole('dialog', { name: 'Atajos de teclado' });
    expect(within(help).getByText('Abrir la paleta de comandos')).toBeInTheDocument();
    expect(within(help).getByText('Ir a Productos')).toBeInTheDocument();
  });

  it('"g p" navega a Productos', async () => {
    const router = renderApp('/settings', true);
    await screen.findByRole('link', { name: 'Productos' });
    await userEvent.keyboard('gp');
    await waitFor(() => expect(router.state.location.pathname).toBe('/catalog/products'));
    expect(await screen.findByRole('heading', { level: 1, name: 'Productos' })).toBeInTheDocument();
  });
});
