import { safeReturnTo } from './userManager';

describe('safeReturnTo', () => {
  it.each([
    ['/catalog/products?x=1', '/catalog/products?x=1'],
    ['/', '/'],
  ])('acepta rutas relativas del mismo origen (%s)', (input, expected) => {
    expect(safeReturnTo(input)).toBe(expected);
  });

  it.each(['//evil.example', 'https://evil.example', 'javascript:alert(1)', '/\\evil.example', '', 42, undefined])(
    'rechaza destinos fuera del origen (%s) y vuelve al inicio',
    (input) => {
      expect(safeReturnTo(input)).toBe('/');
    },
  );

  it('no vuelve a /login ni al callback (evita bucles)', () => {
    expect(safeReturnTo('/login?returnTo=/x')).toBe('/');
    expect(safeReturnTo('/auth/callback?code=1')).toBe('/');
  });
});
