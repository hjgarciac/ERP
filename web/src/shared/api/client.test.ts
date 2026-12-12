import { vi } from 'vitest';

const tokens = vi.hoisted((): { current: string | null; renewed: string | null } => ({ current: 'token-1', renewed: 'token-2' }));

vi.mock('@/shared/auth/userManager', () => ({
  getAccessToken: vi.fn(() => Promise.resolve(tokens.current)),
  renewAccessToken: vi.fn(() => Promise.resolve(tokens.renewed)),
}));

import { authFetch, unwrap, api } from './client';
import { ApiError } from './problem';
import { renewAccessToken } from '@/shared/auth/userManager';

const json = (status: number, body: unknown, type = 'application/json') =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': type } });

describe('authFetch', () => {
  it('envía el Bearer token y el idioma activo', async () => {
    const fetchMock = vi.spyOn(globalThis, 'fetch').mockResolvedValue(json(200, {}));
    await authFetch(new Request('http://localhost/api/v1/me'));
    const sent = fetchMock.mock.calls[0]![0] as Request;
    expect(sent.headers.get('Authorization')).toBe('Bearer token-1');
    expect(sent.headers.get('Accept-Language')).toBe('es-CO');
  });

  it('ante un 401 renueva el token en silencio y repite la petición una sola vez', async () => {
    const fetchMock = vi
      .spyOn(globalThis, 'fetch')
      .mockResolvedValueOnce(json(401, { code: 'auth.unauthenticated' }, 'application/problem+json'))
      .mockResolvedValueOnce(json(200, { ok: true }));
    const response = await authFetch(new Request('http://localhost/api/v1/me'));
    expect(response.status).toBe(200);
    expect(renewAccessToken).toHaveBeenCalledTimes(1);
    expect((fetchMock.mock.calls[1]![0] as Request).headers.get('Authorization')).toBe('Bearer token-2');
  });

  it('si no se puede renovar, devuelve el 401 (la app manda a iniciar sesión)', async () => {
    tokens.renewed = null;
    const fetchMock = vi.spyOn(globalThis, 'fetch').mockResolvedValue(json(401, {}, 'application/problem+json'));
    const response = await authFetch(new Request('http://localhost/api/v1/me'));
    expect(response.status).toBe(401);
    expect(fetchMock).toHaveBeenCalledTimes(1);
    tokens.renewed = 'token-2';
  });

  it('sin red lanza ApiError de red (status 0, transitorio)', async () => {
    vi.spyOn(globalThis, 'fetch').mockRejectedValue(new TypeError('Failed to fetch'));
    const error = await authFetch(new Request('http://localhost/api/v1/me')).catch((e: unknown) => e);
    expect(error).toBeInstanceOf(ApiError);
    expect((error as ApiError).isNetworkError).toBe(true);
  });
});

describe('unwrap con el cliente generado', () => {
  it('devuelve los datos tipados', async () => {
    const me = { userId: 'u', tenantId: 't', username: 'dev' };
    vi.spyOn(globalThis, 'fetch').mockResolvedValue(json(200, me));
    await expect(unwrap(api.GET('/api/v1/me'))).resolves.toEqual(me);
  });

  it('convierte el ProblemDetails en ApiError con su code', async () => {
    vi.spyOn(globalThis, 'fetch').mockResolvedValue(
      json(403, { title: 'Acceso denegado.', status: 403, code: 'auth.permission_denied' }, 'application/problem+json'),
    );
    await expect(unwrap(api.GET('/api/v1/me'))).rejects.toMatchObject({ status: 403, code: 'auth.permission_denied' });
  });
});
