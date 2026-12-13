import { expect, test, type Page } from '@playwright/test';

/**
 * Criterio de terminado de P11: crear, simular y publicar un conjunto de reglas desde la web, contra Erp.Api. Necesita el tipo
 * de reglas de ejemplo (Rules:SampleDefinition, encendido en Development). Cada ejecución deja un conjunto nuevo en el tenant.
 */
test('crear, simular y publicar un conjunto de reglas, y cambiarlo en una versión nueva', async ({ page, request }, testInfo) => {
  const password = process.env['E2E_PASSWORD'] ?? '';
  test.skip(!password, 'Sin E2E_PASSWORD ni deploy/local/.env(.example).');
  const apiIsUp = await request.get('/api/v1/me').then((r) => r.status() === 401, () => false);
  test.skip(!apiIsUp, 'Sin Erp.Api en el entorno local.');
  test.setTimeout(90_000);
  const code = `e2e.${Date.now()}`;
  const shot = (name: string) => page.screenshot({ path: testInfo.outputPath(`${name}.png`), fullPage: true });

  await page.goto('/admin/rules');
  await page.getByRole('button', { name: 'Iniciar sesión' }).click();
  await page.locator('#username').fill(process.env['E2E_USERNAME'] ?? 'dev');
  await page.locator('#password').fill(password);
  await page.locator('#kc-login').click();

  await page.getByRole('button', { name: 'Nuevo conjunto' }).click({ timeout: 20_000 });
  const dialog = page.getByRole('dialog');
  await dialog.getByLabel('Tipo').selectOption('Ejemplo: porcentajes');
  await dialog.getByLabel('Nombre').fill('Descuentos de prueba');
  await dialog.getByLabel('Código').fill(code);
  await dialog.getByRole('button', { name: 'Crear conjunto' }).click();

  await page.getByRole('button', { name: 'Nueva regla' }).click();
  const form = page.getByRole('region', { name: 'Nueva regla' });
  await form.getByLabel('Código').fill('empresas-grandes');
  await form.getByRole('button', { name: 'Añadir condición' }).click();
  const total = form.getByRole('group', { name: 'Condición 1' });
  await total.getByLabel('Comparación').selectOption('es mayor o igual que');
  await total.getByRole('spinbutton', { name: 'Valor' }).fill('1000.50');
  await form.getByRole('button', { name: 'Añadir condición' }).click();
  await form.getByRole('group', { name: 'Condición 2' }).getByLabel('Dato').selectOption('Tipo de tercero');
  await form.getByLabel('Porcentaje').fill('10');
  await shot('1-editor');
  await form.getByRole('button', { name: 'Guardar regla' }).click();
  await expect(page.getByRole('region', { name: 'empresas-grandes' })).toContainText(
    'Cuando Total del documento es mayor o igual que 1.000,5 y Tipo de tercero es igual a Empresa',
  );

  const simulate = async () => {
    const example = page.getByRole('group', { name: 'Caso 1' });
    await example.getByLabel('Total del documento').fill('2000');
    await example.getByLabel('Tipo de tercero').selectOption('Empresa');
    await page.getByRole('button', { name: 'Simular' }).click();
    return page.getByRole('article', { name: 'Caso 1' });
  };
  const first = await simulate();
  await expect(first).toContainText('Se aplica');
  await first.getByText('Ver por qué (empresas-grandes)').click();
  await expect(first).toContainText('Total del documento es mayor o igual que 1.000,5');
  await shot('2-simulador');

  await publish(page, 'Alta');
  await expect(page.getByText('Motivo: Alta').first()).toBeVisible();
  await expect(page.getByRole('button', { name: 'Nueva regla' })).toHaveCount(0);

  await page.getByRole('button', { name: 'Crear borrador' }).click();
  await page.getByRole('button', { name: 'Editar la regla empresas-grandes' }).click();
  await page.getByLabel('Porcentaje').fill('12.5');
  await page.getByRole('button', { name: 'Guardar regla' }).click();
  await expect(page.getByRole('region', { name: 'empresas-grandes' })).toContainText('Porcentaje: 12,5');
  await expect(await simulate()).toContainText('empresas-grandes pasaría de (Porcentaje: 10) a (Porcentaje: 12,5).');
  await shot('3-comparacion');

  await publish(page, 'Sube el porcentaje');
  const history = page.getByRole('region', { name: 'Historial' });
  await expect(history.getByRole('listitem')).toHaveCount(2);
  await history.getByRole('link', { name: 'Versión 1' }).click();
  await expect(page.getByText('Reemplazada')).toBeVisible();
  await expect(page.getByRole('region', { name: 'empresas-grandes' })).toContainText('Porcentaje: 10');
});

async function publish(page: Page, reason: string) {
  await page.getByRole('button', { name: 'Publicar' }).click();
  const dialog = page.getByRole('dialog');
  await dialog.getByLabel('Motivo').fill(reason);
  await dialog.getByRole('button', { name: 'Publicar' }).click();
  await expect(dialog).toBeHidden();
}
