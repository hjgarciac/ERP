import { expect, test } from '@playwright/test';

/**
 * Criterio de terminado de P12 desde la web, contra Erp.Api: habilitar monedas, registrar una tasa con todos sus decimales,
 * corregirla e importar un archivo. Cada ejecución usa una hora distinta del 2 de enero de 2001, lejos de las tasas de trabajo.
 */
test('habilitar monedas, registrar y corregir una tasa e importar un archivo', async ({ page, request }, testInfo) => {
  const password = process.env['E2E_PASSWORD'] ?? '';
  test.skip(!password, 'Sin E2E_PASSWORD ni deploy/local/.env(.example).');
  const apiIsUp = await request.get('/api/v1/me').then((r) => r.status() === 401, () => false);
  test.skip(!apiIsUp, 'Sin Erp.Api en el entorno local.');
  test.setTimeout(90_000);
  const seconds = Math.floor(Date.now() / 1000) % 86_340;
  const time = `${String(Math.floor(seconds / 3600)).padStart(2, '0')}:${String(Math.floor(seconds / 60) % 60).padStart(2, '0')}`;
  const shot = (name: string) => page.screenshot({ path: testInfo.outputPath(`${name}.png`), fullPage: true });

  await page.goto('/admin/currencies');
  await page.getByRole('button', { name: 'Iniciar sesión' }).click();
  await page.locator('#username').fill(process.env['E2E_USERNAME'] ?? 'dev');
  await page.locator('#password').fill(password);
  await page.locator('#kc-login').click();

  const table = page.getByRole('table', { name: 'Monedas' });
  await expect(table).toBeVisible({ timeout: 20_000 });
  for (const code of ['USD', 'VES']) {
    await expect(page.getByText('Cargando')).toHaveCount(0);
    if ((await table.getByRole('rowheader', { name: code }).count()) > 0) continue;
    await page.getByRole('button', { name: 'Habilitar moneda' }).click();
    const dialog = page.getByRole('dialog');
    await dialog.getByLabel('Moneda').selectOption(code);
    await dialog.getByRole('button', { name: 'Guardar' }).click();
    await expect(table.getByRole('rowheader', { name: code })).toBeVisible();
  }
  await shot('1-monedas');

  await page.goto('/admin/exchange-rates');
  await page.getByRole('button', { name: 'Registrar tasa' }).click({ timeout: 20_000 });
  const dialog = page.getByRole('dialog');
  await dialog.getByLabel('De', { exact: true }).selectOption('USD');
  await dialog.getByLabel('A', { exact: true }).selectOption('VES');
  await dialog.getByLabel('Tipo de tasa').selectOption('internal');
  await dialog.getByLabel('Fecha').fill('2001-01-02');
  await dialog.getByLabel('Hora').fill(time);
  await dialog.getByLabel('Tasa', { exact: true }).fill('935.4819');
  await shot('2-registrar');
  await dialog.getByRole('button', { name: 'Guardar' }).click();
  await expect(dialog).toBeHidden();

  const filters = page.getByRole('search', { name: 'Filtros de tasas' });
  await filters.getByLabel('De', { exact: true }).selectOption('USD');
  await filters.getByLabel('A', { exact: true }).selectOption('VES');
  await filters.getByLabel('Tipo de tasa').selectOption('internal');
  await filters.getByLabel('Desde').fill('2001-01-01');
  await filters.getByLabel('Hasta').fill('2001-01-03');
  const rates = page.getByRole('table', { name: 'Tasas de cambio' });
  const moment = time === '00:00' ? '2/01/2001' : `2/01/2001, ${time}`;
  await expect(rates.getByRole('row').filter({ hasText: moment })).toContainText('935,4819');

  await page.getByRole('button', { name: `Corregir la tasa del ${moment}` }).click();
  await dialog.getByLabel('Tasa correcta').fill('936.1234567891');
  await dialog.getByLabel('Motivo').fill('Error de tecleo');
  await dialog.getByRole('button', { name: 'Corregir' }).click();
  await expect(rates.getByRole('row').filter({ hasText: moment })).toContainText('936,1234567891');
  await page.getByRole('button', { name: `Ver el historial de la tasa del ${moment}` }).click();
  await expect(dialog.getByRole('listitem')).toHaveCount(2);
  await expect(dialog).toContainText('Motivo: Error de tecleo');
  await expect(dialog).toContainText('Reemplazada');
  await shot('3-historial');
  await page.keyboard.press('Escape');

  await page.getByRole('button', { name: 'Importar CSV' }).click();
  const file = (lines: string[]) => ({
    name: 'tasas.csv',
    mimeType: 'text/csv',
    buffer: Buffer.from(['from;to;type;date;time;rate', ...lines].join('\n')),
  });
  await dialog.getByLabel('Archivo CSV').setInputFiles(file(['USD;VES;internal;2001-01-03;;1.234,5', 'USD;XXX;internal;2001-01-03;;1']));
  await expect(dialog).toContainText('Línea 2: La tasa no es un número');
  await expect(dialog).toContainText('Línea 3: La moneda XXX no está habilitada.');
  await expect(dialog.getByRole('button', { name: 'Importar' })).toBeDisabled();
  await shot('4-importar');
  const imported = `2001-01-03;${time}:${String(seconds % 60).padStart(2, '0')}`;
  await dialog.getByLabel('Archivo CSV').setInputFiles(file([`USD;VES;internal;${imported};940,5`]));
  await expect(dialog).toContainText('Tasas nuevas: 1.');
  await dialog.getByRole('button', { name: 'Importar' }).click();
  await expect(dialog).toBeHidden();
  await expect(rates).toContainText('940,5');

  const chart = page.getByRole('img', { name: /USD\/VES · Interna/ });
  await chart.hover({ position: { x: 100, y: 100 } });
  await shot('5-tasas');
});
