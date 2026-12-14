import { expect, test } from '@playwright/test';

/**
 * Criterio de terminado de P16 desde la web, contra Erp.Api: los saldos se ven por almacén, ubicación y lote. Usa las existencias
 * de ejemplo que crea `Erp.Migrator up`: todavía no hay documentos que muevan mercancía.
 */
test('las existencias se ven por almacén, ubicación y lote', async ({ page }, testInfo) => {
  const password = process.env['E2E_PASSWORD'] ?? '';
  test.skip(!password, 'Sin E2E_PASSWORD ni deploy/local/.env(.example).');
  test.setTimeout(90_000);
  const shot = (file: string) => page.screenshot({ path: testInfo.outputPath(`${file}.png`), fullPage: true });

  await page.goto('/inventory/stock');
  const apiIsUp = await page.evaluate(() => fetch('/api/v1/inventory/stock').then((r) => r.status === 401, () => false));
  test.skip(!apiIsUp, 'Sin Erp.Api con existencias en el entorno local.');
  await page.getByRole('button', { name: 'Iniciar sesión' }).click();
  await page.locator('#username').fill(process.env['E2E_USERNAME'] ?? 'dev');
  await page.locator('#password').fill(password);
  await page.locator('#kc-login').click();

  const table = page.getByRole('table', { name: 'Existencias' });
  const expired = table.getByRole('row').filter({ hasText: 'L-000' });
  await expect(expired).toContainText('Vencido', { timeout: 20_000 });
  await expect(expired).toContainText('Sin ubicación');
  const inFridge = table.getByRole('row').filter({ hasText: 'L-002' });
  await expect(inFridge).toContainText('EJ-FRIO');
  await expect(inFridge).toContainText('N-01');
  await expect(inFridge).toContainText('120');
  await shot('1-existencias');

  // 100 en mano y 15 reservadas directamente en el almacén; las 24 del estante van en otra fila.
  await page.getByLabel('Almacén', { exact: true }).selectOption({ label: 'EJ-PPAL · Principal (ejemplo)' });
  await page.getByLabel('Buscar producto').fill('cafe');
  await page.getByLabel('Producto', { exact: true }).selectOption({ label: 'EJ-CAFE · Café molido 500 g (ejemplo)' });
  await expect(table.getByRole('row')).toHaveCount(3);
  const cells = await table.getByRole('row').filter({ hasText: 'Sin ubicación' }).getByRole('cell').allInnerTexts();
  expect(cells.slice(-5)).toEqual(['100', '15', '85', '0', 'Unidad']);
  await shot('2-filtros');
});
