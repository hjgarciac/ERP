import { expect, test } from '@playwright/test';

/**
 * Criterio de terminado de P13 desde la web, contra Erp.Api: empresa y sucursal en la cabecera, almacén con ubicaciones y serie de
 * numeración. Reutiliza la empresa y la sucursal de ejecuciones anteriores: el plan limita cuántas puede haber.
 */
test('crear la estructura de una empresa y una serie de numeración', async ({ page, request }, testInfo) => {
  const password = process.env['E2E_PASSWORD'] ?? '';
  test.skip(!password, 'Sin E2E_PASSWORD ni deploy/local/.env(.example).');
  const apiIsUp = await request.get('/api/v1/organization/context').then((r) => r.status() === 401, () => false);
  test.skip(!apiIsUp, 'Sin Erp.Api con el módulo de organización en el entorno local.');
  test.setTimeout(90_000);
  const code = `E${Date.now().toString(36).toUpperCase()}`;
  const shot = (name: string) => page.screenshot({ path: testInfo.outputPath(`${name}.png`), fullPage: true });
  const dialog = page.getByRole('dialog');
  const save = async () => {
    await dialog.getByRole('button', { name: 'Guardar' }).click();
    await expect(dialog).toBeHidden();
  };

  await page.goto('/admin/currencies');
  await page.getByRole('button', { name: 'Iniciar sesión' }).click();
  await page.locator('#username').fill(process.env['E2E_USERNAME'] ?? 'dev');
  await page.locator('#password').fill(password);
  await page.locator('#kc-login').click();
  const currencies = page.getByRole('table', { name: 'Monedas' });
  await expect(currencies).toBeVisible({ timeout: 20_000 });
  if ((await currencies.getByRole('rowheader', { name: 'USD' }).count()) === 0) {
    await page.getByRole('button', { name: 'Habilitar moneda' }).click();
    await dialog.getByLabel('Moneda').selectOption('USD');
    await save();
  }

  await page.goto('/admin/companies');
  const companies = page.getByRole('table', { name: 'Empresas' });
  await expect(companies).toBeVisible({ timeout: 20_000 });
  await expect(page.getByText('Cargando')).toHaveCount(0);
  if ((await companies.getByRole('button', { name: /^Editar/ }).count()) === 0) {
    await page.getByRole('button', { name: 'Nueva empresa' }).click();
    await dialog.getByLabel('Razón social').fill('Empresa de prueba');
    await dialog.getByLabel('País').selectOption('CO');
    await dialog.getByLabel('Moneda base').selectOption('USD');
    await save();
  }
  const branches = page.getByRole('table', { name: 'Sucursales' });
  if ((await branches.getByRole('button', { name: /^Editar/ }).count()) === 0) {
    await page.getByRole('button', { name: 'Nueva sucursal' }).click();
    await dialog.getByLabel('Código').fill('PPAL');
    await dialog.getByLabel('Nombre').fill('Principal');
    await dialog.getByLabel('Zona horaria').selectOption('America/Bogota');
    await save();
  }
  const switcher = page.getByRole('button', { name: /^Empresa y sucursal: / });
  await expect(switcher).toBeVisible();
  await expect(switcher).not.toHaveAccessibleName(/Sin sucursales/);
  await shot('1-empresas');
  await switcher.click();
  await expect(page.getByRole('menuitemradio').first()).toBeVisible();
  await shot('2-selector');
  await page.keyboard.press('Escape');

  await page.goto('/admin/warehouses');
  const warehouses = page.getByRole('table', { name: 'Almacenes' });
  await expect(warehouses).toBeVisible({ timeout: 20_000 });
  await expect(page.getByText('Cargando')).toHaveCount(0);
  if ((await warehouses.getByRole('button', { name: /^Editar/ }).count()) === 0) {
    await page.getByRole('button', { name: 'Nuevo almacén' }).click();
    await dialog.getByLabel('Código').fill('A1');
    await dialog.getByLabel('Nombre').fill('Almacén 1');
    await save();
  }
  await warehouses.getByRole('button', { name: /^Ver las ubicaciones/ }).first().click();
  await page.getByRole('button', { name: 'Nueva ubicación', exact: true }).click();
  await dialog.getByLabel('Código').fill(code);
  await dialog.getByLabel('Nombre').fill(`Pasillo ${code}`);
  await save();
  await page.getByRole('button', { name: `Nueva ubicación en Pasillo ${code}` }).click();
  await dialog.getByLabel('Código').fill(`${code}-1`);
  await dialog.getByLabel('Nombre').fill(`Estante ${code}`);
  await save();
  await page.getByRole('button', { name: `Contenido de Pasillo ${code}` }).click();
  await expect(page.getByText(`Estante ${code}`, { exact: true })).toBeVisible();
  await shot('3-almacenes');

  await page.goto('/admin/numbering');
  await page.getByRole('button', { name: 'Nueva serie' }).click({ timeout: 20_000 });
  await dialog.getByLabel('Tipo de documento').selectOption('Ejemplo: factura');
  await dialog.getByLabel('Código').fill(code);
  await dialog.getByLabel('Prefijo').fill(`${code}-`);
  await dialog.getByLabel('Hasta', { exact: true }).fill('100');
  await dialog.getByLabel('Siguiente número').fill('95');
  await shot('4-nueva-serie');
  await save();
  const row = page.getByRole('row').filter({ hasText: `${code}-95` });
  await expect(row).toContainText('Por agotarse');
  await expect(page.getByRole('region', { name: 'Series que necesitan atención' })).toContainText(`${code} ·`);
  await shot('5-numeracion');

  // Se deja inactiva para que no se acumulen avisos entre ejecuciones.
  await row.getByRole('button', { name: `Editar ${code}` }).click();
  await dialog.getByLabel('En uso').uncheck();
  await save();
  await expect(row).toContainText('Inactivo');
});
