import { expect, test } from '@playwright/test';

/**
 * Criterio de terminado de P14 desde la web, contra Erp.Api: un tercero con roles, contacto, dirección y atributos fiscales, y la
 * búsqueda sin tildes. Cada ejecución crea uno con su propia identificación.
 */
test('registrar un tercero, completar su ficha y encontrarlo', async ({ page }, testInfo) => {
  const password = process.env['E2E_PASSWORD'] ?? '';
  test.skip(!password, 'Sin E2E_PASSWORD ni deploy/local/.env(.example).');
  test.setTimeout(90_000);
  const number = Date.now().toString();
  const name = `Peñón y Compañía ${number}`;
  const shot = (file: string) => page.screenshot({ path: testInfo.outputPath(`${file}.png`), fullPage: true });
  const dialog = page.getByRole('dialog');
  const save = async () => {
    await dialog.getByRole('button', { name: 'Guardar' }).click();
    await expect(dialog).toBeHidden();
  };

  await page.goto('/parties');
  const apiIsUp = await page.evaluate(() => fetch('/api/v1/parties').then((r) => r.status === 401, () => false));
  test.skip(!apiIsUp, 'Sin Erp.Api con el módulo de terceros en el entorno local.');
  await page.getByRole('button', { name: 'Iniciar sesión' }).click();
  await page.locator('#username').fill(process.env['E2E_USERNAME'] ?? 'dev');
  await page.locator('#password').fill(password);
  await page.locator('#kc-login').click();

  const create = async () => {
    await page.getByRole('button', { name: 'Nuevo tercero' }).click({ timeout: 20_000 });
    await dialog.getByLabel('Número de identificación').fill(`${number.slice(0, 5)}.${number.slice(5)}`);
    await dialog.getByLabel('Razón social').fill(name);
    await dialog.getByRole('button', { name: 'Guardar' }).click();
  };
  await create();
  await expect(page.getByRole('heading', { level: 1, name })).toBeVisible();
  await expect(page.getByRole('definition').filter({ hasText: number }).first()).toHaveText(number);
  await shot('1-general');

  await page.getByRole('tab', { name: 'Roles' }).click();
  await page.getByRole('button', { name: 'Asignar el rol Cliente' }).click();
  await dialog.getByLabel('Plazo de pago (días)').fill('30');
  await dialog.getByLabel('Límite de crédito').fill('1500000');
  await shot('2-rol');
  await save();
  const customer = page.getByRole('region', { name: 'Cliente' });
  await expect(customer).toContainText('30 días');
  await expect(customer).toContainText('1.500.000');
  await shot('3-roles');

  await page.getByRole('tab', { name: 'Contactos' }).click();
  await page.getByRole('button', { name: 'Nuevo contacto' }).click();
  await dialog.getByLabel('Nombre').fill('Luis Rojas');
  await dialog.getByLabel('Correo').fill('luis@example.test');
  await save();
  await expect(page.getByRole('list', { name: 'Contactos' })).toContainText('Luis Rojas');

  await page.getByRole('tab', { name: 'Direcciones' }).click();
  await page.getByRole('button', { name: 'Nueva dirección' }).click();
  await dialog.getByLabel('Nombre').fill('Oficina');
  await dialog.getByLabel('Dirección', { exact: true }).fill('Calle 1 # 2-3');
  await dialog.getByLabel('País').selectOption('CO');
  await dialog.getByLabel('Código de municipio').fill('00001');
  await save();
  await expect(page.getByRole('list', { name: 'Direcciones' })).toContainText('00001 · Colombia');

  await page.getByRole('tab', { name: 'Atributos fiscales' }).click();
  for (const [value, from] of [
    ['general', '2025-01-01'],
    ['simplified', '2026-07-01'],
  ] as const) {
    await page.getByRole('button', { name: 'Registrar un valor de Ejemplo: régimen' }).click();
    await dialog.getByLabel('Valor').selectOption(value);
    await dialog.getByLabel('Rige desde').fill(from);
    await save();
  }
  const regime = page.getByRole('region', { name: 'Ejemplo: régimen' });
  const current = regime.getByRole('listitem').filter({ hasText: 'Vigente' });
  await page.getByLabel('Ver a la fecha').fill('2026-06-30');
  await expect(current).toContainText('General');
  await page.getByLabel('Ver a la fecha').fill('2026-07-01');
  await expect(current).toContainText('Simplificado');
  await shot('4-atributos');

  // Sin tildes ni mayúsculas, y la misma identificación escrita de otra forma se rechaza.
  await page.getByRole('link', { name: 'Volver a terceros' }).click();
  await page.getByRole('searchbox').fill(`PENON COMPANIA ${number}`);
  const table = page.getByRole('table', { name: 'Terceros' });
  await expect(table.getByRole('link')).toHaveText([name]);
  await expect(table.getByRole('row').filter({ hasText: name })).toContainText('Cliente');
  await shot('5-busqueda');
  await create();
  await expect(dialog.getByRole('alert')).toContainText('Ya hay un tercero con ese tipo y número de identificación.');
});
