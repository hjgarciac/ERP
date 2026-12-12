import { createMemoryHistory, createRouter, RouterProvider } from '@tanstack/react-router';
import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { AuthContext, type AuthContextProps } from 'react-oidc-context';
import type { Session, User } from './api';
import { routeTree } from '@/app/router';
import type { CurrentIdentity } from '@/shared/auth/me';
import i18n from '@/shared/i18n';
import { regionalStore } from '@/shared/i18n/regional';
import { renderWithProviders } from '@/test/render';
import { createQueryClient } from '@/shared/api/queryClient';
import enErrors from '@/shared/i18n/locales/en-US/errors.json';
import enIdentity from '@/shared/i18n/locales/en-US/identity.json';
import enCommon from '@/shared/i18n/locales/en-US/common.json';
import esErrors from '@/shared/i18n/locales/es-CO/errors.json';
import esIdentity from '@/shared/i18n/locales/es-CO/identity.json';
import esCommon from '@/shared/i18n/locales/es-CO/common.json';

const me: CurrentIdentity = {
  userId: 'sub-1',
  tenantId: 't-1',
  username: 'ana@example.com',
  email: 'ana@example.com',
  displayName: 'Ana Pérez',
  language: 'es-CO',
  timeZone: 'America/Bogota',
  permissions: [
    'identity.users.read',
    'identity.users.invite',
    'identity.users.manage',
    'identity.sessions.read',
    'identity.sessions.revoke',
    'identity.policy.read',
    'identity.policy.manage',
  ],
};

const luis: User = {
  id: 'u-2',
  email: 'luis@example.com',
  firstName: 'Luis',
  lastName: 'Gómez',
  displayName: 'Luis Gómez',
  status: 'active',
  language: 'es-CO',
  timeZone: 'America/Bogota',
  isAdministrator: false,
  syncStatus: 'synced',
  syncError: null,
  invitationSentAt: '2026-12-01T12:00:00Z',
  activatedAt: '2026-12-02T12:00:00Z',
  blockedAt: null,
};

const session = (id: string, isCurrent: boolean): Session => ({
  id,
  ipAddress: `203.0.113.${id}`,
  startedAt: '2026-12-10T12:00:00Z',
  lastAccessAt: '2026-12-10T13:00:00Z',
  isCurrent,
});

type Handler = (request: { body: unknown; url: URL; key: string | null }) => [status: number, body?: unknown];

/** Api simulada a nivel de fetch: se prueba también el cliente HTTP. Las rutas no declaradas fallan la prueba. */
function mockApi(routes: Record<string, Handler>) {
  const calls: string[] = [];
  vi.spyOn(globalThis, 'fetch').mockImplementation(async (input) => {
    const request = input as Request;
    const url = new URL(request.url);
    const route = `${request.method} ${url.pathname.replace('/api/v1', '')}`;
    calls.push(route + url.search);
    const handler = routes[route] ?? (route === 'GET /me' ? (): [number, unknown] => [200, me] : undefined);
    if (!handler) throw new Error(`Ruta no simulada: ${route}`);
    const text = request.method === 'GET' ? '' : await request.text();
    const [status, body] = handler({ body: text ? (JSON.parse(text) as unknown) : null, url, key: request.headers.get('Idempotency-Key') });
    return new Response(body === undefined ? null : JSON.stringify(body), {
      status,
      headers: { 'Content-Type': status >= 400 ? 'application/problem+json' : 'application/json' },
    });
  });
  return calls;
}

function renderApp(path: string) {
  const queryClient = createQueryClient({ onUnauthorized: () => undefined });
  const router = createRouter({
    routeTree,
    history: createMemoryHistory({ initialEntries: [path] }),
    context: { auth: { isAuthenticated: true }, queryClient },
  });
  renderWithProviders(
    <AuthContext.Provider value={{ isAuthenticated: true, isLoading: false, user: null } as unknown as AuthContextProps}>
      <RouterProvider router={router} />
    </AuthContext.Provider>,
    queryClient,
  );
  return router;
}

const problem = (status: number, code: string, extra: object = {}): [number, unknown] => [status, { status, code, title: code, ...extra }];

describe('usuarios', () => {
  it('lista los usuarios pidiendo a la Api el orden y los filtros', async () => {
    const calls = mockApi({ 'GET /identity/users': () => [200, { items: [luis], nextCursor: null }] });
    renderApp('/admin/users');

    expect(await screen.findByRole('link', { name: 'Luis Gómez' })).toHaveAttribute('href', '/admin/users/u-2');
    await userEvent.selectOptions(screen.getByLabelText('Estado'), 'Bloqueado');
    await userEvent.click(screen.getByRole('button', { name: 'Correo' }));

    await waitFor(() => expect(calls).toContain('GET /identity/users?Limit=25&sort=email&status=blocked'));
    expect(calls).toContain('GET /identity/users?Limit=25&sort=displayName');
  });

  it('sin permisos, el menú no ofrece la administración ni la lista ofrece invitar', async () => {
    mockApi({
      'GET /me': () => [200, { ...me, permissions: [] }],
      'GET /identity/users': () => problem(403, 'auth.permission_denied'),
    });
    renderApp('/admin/users');

    expect(await screen.findByText('No tienes el permiso necesario para esta acción.')).toBeInTheDocument();
    const nav = screen.getByRole('navigation', { name: 'Menú principal' });
    expect(within(nav).getByRole('link', { name: 'Mi perfil' })).toBeInTheDocument();
    expect(within(nav).queryByRole('link', { name: 'Usuarios' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Invitar usuario' })).not.toBeInTheDocument();
  });

  it('al invitar muestra cada error en su campo y, corregido, abre el detalle del invitado', async () => {
    const sent: unknown[] = [];
    const invited = { ...luis, status: 'invited', activatedAt: null, invitationSentAt: null };
    mockApi({
      'GET /identity/users': () => [200, { items: [], nextCursor: null }],
      'GET /identity/users/u-2': () => [200, invited],
      'GET /identity/users/u-2/sessions': () => [200, { items: [] }],
      'POST /identity/users': ({ body, key }) => {
        sent.push(body);
        expect(key).toMatch(/^[0-9a-f-]{36}$/);
        return sent.length === 1
          ? problem(400, 'validation.failed', { errors: { email: [{ code: 'identity.user.email_invalid' }], firstName: [{ code: 'validation.not_empty' }] } })
          : [201, invited];
      },
    });
    const router = renderApp('/admin/users');

    await userEvent.click(await screen.findByRole('button', { name: 'Invitar usuario' }));
    const dialog = await screen.findByRole('dialog', { name: 'Invitar usuario' });
    await userEvent.type(within(dialog).getByLabelText('Apellidos'), 'Gómez');
    await userEvent.click(within(dialog).getByRole('button', { name: 'Enviar invitación' }));

    expect(await within(dialog).findByText('Escribe un correo válido.')).toBeInTheDocument();
    expect(within(dialog).getByLabelText('Nombres')).toHaveAccessibleDescription('Este campo es obligatorio.');

    await userEvent.type(within(dialog).getByLabelText('Correo'), 'luis@example.com');
    await userEvent.type(within(dialog).getByLabelText('Nombres'), 'Luis');
    await userEvent.click(within(dialog).getByRole('button', { name: 'Enviar invitación' }));

    await waitFor(() => expect(router.state.location.pathname).toBe('/admin/users/u-2'));
    expect(await screen.findByRole('button', { name: 'Reenviar invitación' })).toBeInTheDocument();
    expect(sent[1]).toEqual({
      email: 'luis@example.com',
      firstName: 'Luis',
      lastName: 'Gómez',
      language: 'es-CO',
      timeZone: 'America/Bogota',
      isAdministrator: false,
    });
  });

  it('bloquear pide confirmación y deja el usuario listo para activarse', async () => {
    let user = luis;
    const calls = mockApi({
      'GET /identity/users/u-2': () => [200, user],
      'GET /identity/users/u-2/sessions': () => [200, { items: [] }],
      'POST /identity/users/u-2/block': () => [200, (user = { ...luis, status: 'blocked', blockedAt: '2026-12-11T10:00:00Z' })],
    });
    renderApp('/admin/users/u-2');

    await userEvent.click(await screen.findByRole('button', { name: 'Bloquear' }));
    expect(calls).not.toContain('POST /identity/users/u-2/block');
    const dialog = await screen.findByRole('dialog', { name: '¿Bloquear a Luis Gómez?' });
    await userEvent.click(within(dialog).getByRole('button', { name: 'Bloquear' }));

    expect(await screen.findByRole('button', { name: 'Activar' })).toBeInTheDocument();
    expect(screen.getByText('Bloqueado')).toBeInTheDocument();
  });

  it('en su propio detalle un administrador no puede bloquearse, y una cuenta con error dice por qué', async () => {
    mockApi({
      'GET /identity/users/u-1': () => [200, { ...luis, id: 'u-1', email: me.email, syncStatus: 'failed', syncError: 'identity.sync.email_unavailable' }],
      'GET /identity/users/u-1/sessions': () => [200, { items: [] }],
    });
    renderApp('/admin/users/u-1');

    expect(await screen.findByRole('alert')).toHaveTextContent('Ese correo ya se usa en otra cuenta.');
    expect(screen.queryByRole('button', { name: 'Bloquear' })).not.toBeInTheDocument();
  });
});

describe('seguridad', () => {
  it('activa la verificación en dos pasos obligatoria', async () => {
    let mfaRequired = false;
    mockApi({
      'GET /identity/security-policy': () => [200, { mfaRequired }],
      'PUT /identity/security-policy': ({ body }) => {
        mfaRequired = (body as { mfaRequired: boolean }).mfaRequired;
        return [200, { mfaRequired }];
      },
    });
    renderApp('/admin/security');

    const toggle = await screen.findByRole('checkbox', { name: 'Exigir verificación en dos pasos' });
    await waitFor(() => expect(toggle).toBeEnabled());
    await userEvent.click(toggle);

    await waitFor(() => expect(toggle).toBeEnabled());
    expect(toggle).toBeChecked();
    expect(mfaRequired).toBe(true);
  });
});

describe('mi cuenta', () => {
  afterEach(() => i18n.changeLanguage('es-CO'));

  it('la sesión actual no se puede cerrar desde la lista; las demás sí', async () => {
    let items = [session('1', true), session('2', false)];
    const calls = mockApi({
      'GET /me/sessions': () => [200, { items }],
      'DELETE /me/sessions/2': () => {
        items = [session('1', true)];
        return [204];
      },
    });
    renderApp('/account/sessions');

    const current = (await screen.findByText('Esta sesión')).closest('tr')!;
    expect(within(current).queryByRole('button')).not.toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: /^Cerrar la sesión de 203\.0\.113\.2/ }));

    await waitFor(() => expect(screen.queryByText('203.0.113.2')).not.toBeInTheDocument());
    expect(calls).toContain('DELETE /me/sessions/2');
    expect(screen.queryByRole('button', { name: 'Cerrar las demás sesiones' })).not.toBeInTheDocument();
  });

  it('guardar el perfil aplica el idioma y la zona horaria a toda la interfaz', async () => {
    mockApi({ 'PUT /me/profile': ({ body }) => [200, { ...luis, ...(body as object) }] });
    renderApp('/account/profile');

    await userEvent.selectOptions(await screen.findByLabelText('Idioma'), 'en-US');
    await userEvent.selectOptions(screen.getByLabelText('Zona horaria'), 'Europe/Madrid');
    await userEvent.click(screen.getByRole('button', { name: 'Guardar' }));

    expect(await screen.findByRole('heading', { level: 1, name: 'My profile' })).toBeInTheDocument();
    expect(regionalStore.get().timeZone).toBe('Europe/Madrid');
    expect(screen.getByRole('button', { name: 'Save' })).toBeDisabled();
  });

  it('un usuario bloqueado solo ve el aviso y la opción de salir', async () => {
    mockApi({ 'GET /me': () => problem(403, 'user.blocked'), 'GET /me/sessions': () => problem(403, 'user.blocked') });
    renderApp('/account/sessions');

    expect(await screen.findByRole('heading', { name: 'Sin acceso' })).toBeInTheDocument();
    expect(screen.getByText(/Tu usuario está bloqueado/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Cerrar sesión' })).toBeInTheDocument();
    expect(screen.queryByRole('navigation')).not.toBeInTheDocument();
  });
});

it('los dos idiomas tienen las mismas claves', () => {
  const keys = (value: unknown, path = ''): string[] =>
    typeof value === 'object' && value !== null
      ? Object.entries(value).flatMap(([k, v]) => keys(v, `${path}.${k}`))
      : // El español distingue un plural más (_many).
        path.endsWith('_many')
        ? []
        : [path];
  for (const [es, en] of [
    [esIdentity, enIdentity],
    [esErrors, enErrors],
    [esCommon, enCommon],
  ]) {
    expect(keys(en).sort()).toEqual(keys(es).sort());
  }
});
