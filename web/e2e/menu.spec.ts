import { expect, test } from '@playwright/test';

/**
 * La web, la Api y la base deben ser de la misma versión. Con una Api anterior el menú responde 404; con la base sin migrar,
 * 500. En ambos casos la cuenta entra bien y la app queda sin navegación.
 */
test('al iniciar sesión, la Api responde a todo lo que pide la pantalla y el menú se ve', async ({ page }) => {
  const password = process.env['E2E_PASSWORD'] ?? '';
  test.skip(!password, 'Sin E2E_PASSWORD ni deploy/local/.env(.example).');
  const failed: string[] = [];
  page.on('response', (response) => {
    const { pathname } = new URL(response.url());
    if (pathname.startsWith('/api/') && response.status() >= 400) failed.push(`${response.status()} ${pathname}`);
  });

  await page.goto('/');
  await page.getByRole('button', { name: 'Iniciar sesión' }).click();
  await page.locator('#username').fill(process.env['E2E_USERNAME'] ?? 'dev');
  await page.locator('#password').fill(password);
  await page.locator('#kc-login').click();

  const nav = page.getByRole('navigation', { name: 'Menú principal' });
  await expect(nav.getByRole('link', { name: /Inicio/ }).or(nav.getByRole('alert'))).toBeVisible({ timeout: 20_000 });
  expect(failed, 'Reinicia Erp.Api y ejecuta «dotnet run --project tools/Erp.Migrator -- up».').toEqual([]);
  await expect(nav.getByRole('link', { name: /Mis sesiones/ })).toBeVisible();
});
