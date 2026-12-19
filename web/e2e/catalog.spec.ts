import { expect, test } from '@playwright/test';

/**
 * Criterio de terminado de P15 desde la web, contra Erp.Api: un producto con caja y unidad, una variante y sus precios por lista
 * se resuelven según la unidad, la cantidad y la fecha. Cada ejecución crea los suyos; su lista queda como predeterminada.
 */
test('un producto con caja, una variante y un precio por lista se resuelven', async ({ page }, testInfo) => {
  const password = process.env['E2E_PASSWORD'] ?? '';
  test.skip(!password, 'Sin E2E_PASSWORD ni deploy/local/.env(.example).');
  test.setTimeout(120_000);
  const number = Date.now().toString();
  const sku = `CAM-${number}`;
  const name = `Camisa Ñandú ${number}`;
  const list = `Lista ${number}`;
  const shot = (file: string) => page.screenshot({ path: testInfo.outputPath(`${file}.png`), fullPage: true });
  const dialog = page.getByRole('dialog');
  const save = async () => {
    await dialog.getByRole('button', { name: 'Guardar' }).click();
    await expect(dialog).toBeHidden();
  };

  await page.goto('/catalog/products');
  const apiIsUp = await page.evaluate(() => fetch('/api/v1/catalog/price-lists').then((r) => r.status === 401, () => false));
  test.skip(!apiIsUp, 'Sin Erp.Api con listas de precios en el entorno local.');
  await page.getByRole('button', { name: 'Iniciar sesión' }).click();
  await page.locator('#username').fill(process.env['E2E_USERNAME'] ?? 'dev');
  await page.locator('#password').fill(password);
  await page.locator('#kc-login').click();

  await page.getByRole('button', { name: 'Nuevo producto' }).click({ timeout: 20_000 });
  await dialog.getByLabel('SKU').fill(sku);
  await dialog.getByLabel('Nombre').fill(name);
  await dialog.getByLabel('Lotes').check();
  await shot('1-nuevo');
  await save();
  await expect(page.getByRole('heading', { level: 1, name })).toBeVisible();

  await page.getByRole('tab', { name: 'Unidades y códigos' }).click();
  await page.getByRole('button', { name: 'Agregar unidad' }).click();
  await dialog.getByLabel('Unidad', { exact: true }).selectOption({ label: 'Caja' });
  await dialog.getByLabel('Unidad por Caja').fill('12');
  await save();
  await expect(page.getByRole('list', { name: 'Unidades alternas' })).toContainText('1 Caja = 12 Unidad');
  await shot('2-unidades');

  await page.getByRole('tab', { name: 'Variantes' }).click();
  await page.getByRole('button', { name: 'Nueva variante' }).click();
  await dialog.getByLabel('SKU').fill(`${sku}-M`);
  await dialog.getByRole('textbox', { name: 'Atributo 1' }).fill('Talla');
  await dialog.getByLabel('Valor 1').fill('M');
  await save();
  await expect(page.getByRole('table', { name: 'Variantes' })).toContainText(`${sku}-M`);
  await shot('3-variantes');

  await page.goto('/catalog/price-lists');
  await page.getByRole('button', { name: 'Nueva lista' }).click({ timeout: 20_000 });
  await dialog.getByLabel('Nombre').fill(list);
  await dialog.getByLabel('Moneda', { exact: true }).selectOption('COP');
  await dialog.getByLabel('Predeterminada de su moneda').check();
  await save();
  await expect(page.getByText('Predeterminada en COP')).toBeVisible();

  await page.goto('/catalog/products');
  await page.getByRole('searchbox').fill(`nandu ${number}`);
  await page.getByRole('link', { name, exact: true }).click();
  await page.getByRole('tab', { name: 'Precios' }).click();
  for (const [unit, price, min, from] of [
    ['Unidad', '1000', '', '2026-01-01'],
    ['Unidad', '900.5', '24', '2026-01-01'],
    ['Caja', '11000', '', '2026-07-01'],
  ] as const) {
    await page.getByRole('button', { name: 'Registrar precio' }).click();
    await dialog.getByLabel('Lista de precios').selectOption({ label: `${list} (COP)` });
    await dialog.getByLabel('Precio (COP)').fill(price);
    await dialog.getByLabel('Por cada').selectOption({ label: unit });
    await dialog.getByLabel('Desde cantidad').fill(min);
    await dialog.getByLabel('Rige desde').fill(from);
    await save();
  }
  await expect(page.getByRole('table', { name: `Precios de ${name}` }).getByRole('row')).toHaveCount(4);
  await shot('4-precios');

  // La variante lleva su código por caja y usa los precios del producto principal.
  await page.getByRole('tab', { name: 'Variantes' }).click();
  await page.getByRole('link', { name: `${sku}-M` }).click();
  await page.getByRole('tab', { name: 'Unidades y códigos' }).click();
  await page.getByRole('button', { name: 'Agregar código' }).click();
  await dialog.getByLabel('Código').fill(number);
  await dialog.getByLabel('Unidad que identifica').selectOption({ label: 'Caja' });
  await save();

  await page.getByRole('tab', { name: 'Precios' }).click();
  const lookup = page.getByRole('region', { name: 'Consultar precio' });
  const resolve = async (quantity: string, unit: string, date: string, expected: RegExp, source: string) => {
    await lookup.getByLabel('Cantidad').fill(quantity);
    await lookup.getByLabel('Unidad').selectOption({ label: unit });
    await lookup.getByLabel('Fecha de la venta').fill(date);
    await lookup.getByLabel('Moneda', { exact: true }).selectOption('COP');
    await expect(lookup).toContainText(expected);
    await expect(lookup).toContainText(source);
  };
  await resolve('1', 'Unidad', '2026-08-01', /\s1\.000\D/, 'Saldrán 1 Unidad');
  await resolve('24', 'Unidad', '2026-08-01', /\s900,5/, 'precio por Unidad desde 24');
  await resolve('1', 'Caja', '2026-06-30', /\s12\.000\D/, 'Saldrán 12 Unidad');
  await resolve('1', 'Caja', '2026-07-01', /\s11\.000\D/, 'precio por Caja');
  await shot('5-consulta');

  await page.getByRole('link', { name: 'Productos' }).first().click();
  await page.getByLabel('Buscar por código de barras').fill(number);
  await page.getByLabel('Buscar por código de barras').press('Enter');
  await expect(page.getByText(`${number}: Caja`, { exact: true })).toBeVisible();
  await expect(page.getByRole('heading', { level: 1 })).toContainText(name);
});
