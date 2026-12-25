import { createMemoryHistory, RouterProvider } from '@tanstack/react-router';
import { AuthContext, type AuthContextProps } from 'react-oidc-context';
import { renderWithProviders } from './render';
import { createAppRouter } from '@/app/router';
import { createQueryClient } from '@/shared/api/queryClient';
import type { CurrentIdentity } from '@/shared/auth/me';
import type { MenuItem } from '@/shared/layout/menu';

type Reply = [status: number, body?: unknown];
export type Handler = (request: { body: unknown; url: URL; key: string | null }) => Reply | Promise<Reply>;

/** Lo que pide la carcasa en cualquier pantalla: la identidad, un menú vacío y ninguna empresa. */
function shellRoute(route: string, me: CurrentIdentity): Handler | undefined {
  if (route === 'GET /me') return () => [200, me];
  if (route === 'GET /me/menu') return () => [200, { items: [] }];
  if (route === 'GET /me/menu/shortcuts') return () => [200, { favorites: [], recents: [] }];
  if (route === 'GET /organization/context') return () => [200, { companies: [], branches: [], warehouses: [] }];
  return route.startsWith('PUT /me/menu/recents/') ? () => [204] : undefined;
}

/** Api simulada a nivel de fetch: se prueba también el cliente HTTP. Las rutas no declaradas fallan la prueba. */
export function mockApi(me: CurrentIdentity, routes: Record<string, Handler>) {
  const calls: string[] = [];
  vi.spyOn(globalThis, 'fetch').mockImplementation(async (input) => {
    const request = input as Request;
    const url = new URL(request.url);
    const route = `${request.method} ${url.pathname.replace('/api/v1', '')}`;
    calls.push(route + url.search);
    const handler = routes[route] ?? shellRoute(route, me);
    if (!handler) throw new Error(`Ruta no simulada: ${route}`);
    const text = request.method === 'GET' ? '' : await request.text();
    // Los archivos (importaciones) llegan tal cual; el resto es JSON.
    const json = request.headers.get('Content-Type')?.includes('json') ?? true;
    const parsed = text && json ? (JSON.parse(text) as unknown) : text || null;
    const [status, body] = await handler({ body: parsed, url, key: request.headers.get('Idempotency-Key') });
    return new Response(body === undefined ? null : JSON.stringify(body), {
      status,
      headers: { 'Content-Type': status >= 400 ? 'application/problem+json' : 'application/json' },
    });
  });
  return calls;
}

export function renderApp(path: string) {
  const queryClient = createQueryClient({ onUnauthorized: () => undefined });
  const router = createAppRouter(
    { auth: { isAuthenticated: true }, queryClient },
    createMemoryHistory({ initialEntries: [path] }),
  );
  renderWithProviders(
    <AuthContext.Provider value={{ isAuthenticated: true, isLoading: false, user: null } as unknown as AuthContextProps}>
      <RouterProvider router={router} />
    </AuthContext.Provider>,
    queryClient,
  );
  return router;
}

/** Lo que pide la lista de productos sin ninguno: para las pruebas que solo pasan por ella. */
export const emptyCatalog: Record<string, Handler> = {
  'GET /catalog/products': () => [200, { items: [], nextCursor: null }],
  'GET /catalog/categories': () => [200, { items: [] }],
  'GET /catalog/uoms': () => [200, { items: [], categories: [] }],
};

export const problem = (status: number, code: string, extra: object = {}): [number, unknown] => [status, { status, code, title: code, ...extra }];

export const menuItem = (
  code: string,
  label: string,
  route: string | null,
  parentCode: string | null = null,
  keywords: string[] = [],
): MenuItem => ({ code, label, route, parentCode, keywords, icon: 'circle' });
