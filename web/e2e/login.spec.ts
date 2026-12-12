import { expect, test } from '@playwright/test';

/** Inicia sesión contra Keycloak local (Authorization Code + PKCE) y verifica la carcasa de la app. */
test('inicia sesión con Keycloak, ve el layout y cierra sesión', async ({ page }, testInfo) => {
  const username = process.env['E2E_USERNAME'] ?? 'dev';
  const password = process.env['E2E_PASSWORD'] ?? '';
  test.skip(!password, 'Sin E2E_PASSWORD ni deploy/local/.env(.example).');

  // 1) Ruta protegida sin sesión → /login conservando el destino.
  await page.goto('/catalog/products');
  await expect(page).toHaveURL(/\/login\?returnTo=/);
  await expect(page.getByRole('heading', { name: 'Iniciar sesión' })).toBeVisible();

  // 2) Redirección a Keycloak (realm erp) y login.
  await page.getByRole('button', { name: 'Iniciar sesión' }).click();
  await expect(page).toHaveURL(/localhost:8080\/realms\/erp\/protocol\/openid-connect\/auth.*code_challenge_method=S256/);
  await page.locator('#username').fill(username);
  await page.locator('#password').fill(password);
  await page.locator('#kc-login').click();

  // 3) De vuelta en la app, en la ruta original y sin code/state en la URL.
  await expect(page).toHaveURL('/catalog/products');
  const nav = page.getByRole('navigation', { name: 'Menú principal' });
  await expect(nav).toBeVisible();
  await expect(nav.getByRole('link', { name: /Productos/ })).toHaveAttribute('aria-current', 'page');
  await expect(page.getByRole('button', { name: /Menú de usuario de Dev Local/ })).toBeVisible();
  await expect(page.getByRole('button', { name: /Empresa y sucursal/ })).toBeVisible();
  await expect(page.getByRole('heading', { level: 1, name: 'Productos' })).toBeVisible();
  await expect(page.getByRole('table')).toContainText('SKU-00001');
  await testInfo.attach('layout', { body: await page.screenshot({ fullPage: true }), contentType: 'image/png' });

  // 4) Paleta de comandos (Ctrl+K) para ir a Inicio.
  await page.keyboard.press('Control+K');
  const palette = page.getByRole('dialog', { name: 'Paleta de comandos' });
  await expect(palette).toBeVisible();
  await page.keyboard.type('inicio');
  await page.keyboard.press('Enter');
  await expect(page).toHaveURL('/');
  await expect(page.getByRole('heading', { level: 1, name: 'Hola, Dev Local' })).toBeVisible();

  // 5) Ayuda de atajos con "?".
  await page.locator('main').click();
  await page.keyboard.press('?');
  await expect(page.getByRole('dialog', { name: 'Atajos de teclado' })).toBeVisible();
  await page.keyboard.press('Escape');

  // 6) Pantallas angostas: la cabecera no desborda y el menú de usuario (con "Cerrar sesión") sigue a la vista.
  const desktop = page.viewportSize();
  for (const width of [360, 720, 1024]) {
    await page.setViewportSize({ width, height: 800 });
    const overflow = await page.evaluate<number>('document.documentElement.scrollWidth - document.documentElement.clientWidth');
    expect(overflow, `desborde horizontal a ${width}px`).toBeLessThanOrEqual(0);
    const userMenu = await page.getByRole('button', { name: /Menú de usuario de Dev Local/ }).boundingBox();
    expect(userMenu, `menú de usuario a ${width}px`).not.toBeNull();
    expect(userMenu!.x + userMenu!.width, `menú de usuario dentro de la pantalla a ${width}px`).toBeLessThanOrEqual(width);
  }
  if (desktop) await page.setViewportSize(desktop);

  // 7) Cierre de sesión (RP-initiated logout en Keycloak) → /login con aviso.
  await page.getByRole('button', { name: /Menú de usuario de Dev Local/ }).click();
  await page.getByRole('menuitem', { name: 'Cerrar sesión' }).click();
  await expect(page).toHaveURL(/\/login$/);
  await expect(page.getByText('Cerraste sesión correctamente.')).toBeVisible();

  // La sesión de Keycloak también terminó: una ruta protegida vuelve a pedir login.
  await page.goto('/');
  await expect(page).toHaveURL(/\/login/);
});
