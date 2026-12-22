import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { permissions, type PriceList, type PriceRow, type Product, type ProductDetail, type Unit } from './api';
import { toProductTab } from './tabs';
import type { CurrentIdentity } from '@/shared/auth/me';
import { plainDecimal } from '@/shared/lib/text';
import { mockApi, problem, renderApp, type Handler } from '@/test/app';

const me: CurrentIdentity = {
  userId: 'sub-1',
  tenantId: 't-1',
  username: 'ana@example.com',
  email: 'ana@example.com',
  displayName: 'Ana Pérez',
  language: 'es-CO',
  timeZone: 'America/Bogota',
  permissions: Object.values(permissions),
  modules: ['catalog'],
  features: [],
  flags: [],
};

const unit = (code: string, name: string, category: string, factor: string | null, decimals: number, id: string | null = null): Unit => ({
  code,
  name,
  category,
  factor,
  decimals,
  isActive: true,
  id,
  rowVersion: id ? 1 : null,
});
const units = [
  unit('unit', 'Unidad', 'unit', '1', 0),
  unit('dozen', 'Docena', 'unit', '12', 0),
  unit('box', 'Caja', 'unit', null, 0),
  unit('kg', 'Kilogramo', 'weight', '1', 6),
];

const shirt: Product = {
  id: 'p-1',
  parentId: null,
  sku: 'CAM',
  name: 'Camisa',
  categoryId: null,
  type: 'stockable',
  baseUnit: 'unit',
  tracksLots: true,
  tracksSerials: false,
  tracksExpiry: false,
  isWeighable: false,
  costingMethod: 'average',
  taxCategory: null,
  withholdingCategory: null,
  isActive: true,
  attributes: [],
  rowVersion: 5,
};
const medium: Product = {
  ...shirt,
  id: 'v-1',
  parentId: 'p-1',
  sku: 'CAM-M',
  name: 'Camisa M / Rojo',
  attributes: [
    { name: 'Talla', value: 'M' },
    { name: 'Color', value: 'Rojo' },
  ],
  rowVersion: 2,
};
const box = { unit: 'box', factor: '12.0000000000', forPurchase: true, forSale: true, forStock: false, isActive: true, rowVersion: 3 };
const detail: ProductDetail = { product: shirt, parent: null, units: [box], barcodes: [], variants: [medium], components: [] };
const list: PriceList = {
  id: 'l-1',
  name: 'General',
  currency: 'COP',
  pricesIncludeTax: true,
  isDefault: true,
  validFrom: null,
  validTo: null,
  isActive: true,
  rowVersion: 1,
};
const priceRow: PriceRow = {
  sku: 'CAM',
  productName: 'Camisa',
  price: {
    id: 'pr-1',
    priceListId: 'l-1',
    productId: 'p-1',
    unit: 'unit',
    minQuantity: '10.000000',
    price: '50000.50000000',
    validFrom: '2026-01-01',
    validTo: null,
    isVoided: false,
    rowVersion: 7,
  },
};

const page = (...items: unknown[]): [number, unknown] => [200, { items, nextCursor: null }];
const routes = (extra: Record<string, Handler> = {}): Record<string, Handler> => ({
  'GET /catalog/uoms': () => [200, { items: units, categories: ['unit', 'weight', 'volume', 'length'] }],
  'GET /catalog/categories': () => [200, { items: [{ id: 'c-1', name: 'Ropa', isActive: true, rowVersion: 1 }] }],
  'GET /catalog/tax-categories': () => [200, { items: [], withholdingItems: [{ key: 'xx.goods', name: 'Compras' }] }],
  'GET /catalog/products': () => page({ ...shirt, categoryId: 'c-1' }, medium),
  'GET /catalog/products/p-1': () => [200, detail],
  'GET /catalog/price-lists': () => [200, { items: [list], currencies: ['COP', 'USD'] }],
  'GET /catalog/prices': () => page(priceRow),
  ...extra,
});
/** Guarda lo enviado y responde con eso. */
const capture = (sent: unknown[], response: [number, unknown]): Handler => ({ body, key }) => {
  if (!key) return problem(400, 'idempotency.key_required');
  sent.push(body);
  return response;
};
const slow = { timeout: 5000 };

describe('ayudas', () => {
  it('escribe los decimales de la Api sin ceros sobrantes ni pérdida', () => {
    expect(['12.0000000000', '0.0833333333', '100', '0.50', 1200].map(plainDecimal)).toEqual(['12', '0.0833333333', '100', '0.5', '1200']);
  });

  it('una pestaña desconocida es la primera', () => {
    expect([toProductTab('prices'), toProductTab('general'), toProductTab('x')]).toEqual([{ tab: 'prices' }, {}, {}]);
  });
});

describe('lista de productos', () => {
  it('muestra productos y variantes, busca y filtra', async () => {
    const calls = mockApi(me, routes());
    renderApp('/catalog/products');
    const user = userEvent.setup();

    expect(await screen.findByRole('link', { name: 'Camisa' }, slow)).toHaveAttribute('href', '/catalog/products/p-1');
    expect(screen.getByRole('row', { name: /Camisa M \/ Rojo.*Variante/ })).toBeInTheDocument();
    expect(screen.getByRole('cell', { name: 'Ropa' })).toBeInTheDocument();
    await user.type(screen.getByRole('searchbox'), 'cam');
    await user.selectOptions(screen.getByRole('combobox', { name: /Tipo/ }), 'Servicio');

    await waitFor(() => {
      const url = new URL(calls.findLast((c) => c.startsWith('GET /catalog/products?'))!.slice(4), 'http://x');
      expect([url.searchParams.get('search'), url.searchParams.get('type')]).toEqual(['cam', 'service']);
    });
  });

  it('un código de barras leído abre la ficha; uno desconocido lo dice', async () => {
    mockApi(
      me,
      routes({
        'GET /catalog/products/by-barcode': ({ url }) =>
          url.searchParams.get('code') === '770' ? [200, { productId: 'p-1', unit: 'box' }] : problem(404, 'catalog.barcode.not_found'),
      }),
    );
    const router = renderApp('/catalog/products');
    const user = userEvent.setup();

    const input = await screen.findByLabelText('Buscar por código de barras', {}, slow);
    await user.type(input, '999{Enter}');
    expect(await screen.findByText('Ningún producto tiene ese código de barras.')).toBeInTheDocument();
    expect(input).toHaveAttribute('aria-invalid', 'true');
    await user.clear(input);
    await user.type(input, ' 770 {Enter}');

    expect(await screen.findByRole('heading', { level: 1, name: 'Camisa' })).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/catalog/products/p-1');
  });

  it('crea un producto pesable: las opciones dependen de la unidad base', async () => {
    const sent: Record<string, unknown>[] = [];
    mockApi(me, routes({ 'POST /catalog/products': capture(sent, [201, shirt]) }));
    const router = renderApp('/catalog/products');
    const user = userEvent.setup();

    await user.click(await screen.findByRole('button', { name: 'Nuevo producto' }, slow));
    const dialog = await screen.findByRole('dialog');
    await user.type(await within(dialog).findByLabelText('SKU'), 'QUE');
    await user.type(within(dialog).getByLabelText('Nombre'), 'Queso');
    await user.selectOptions(within(dialog).getByLabelText('Concepto de retención'), 'Compras');
    expect(within(dialog).getByLabelText('Pesable')).toBeDisabled();
    await user.click(within(dialog).getByLabelText('Números de serie'));
    await user.selectOptions(within(dialog).getByLabelText('Unidad base'), 'Kilogramo');
    expect(within(dialog).getByLabelText('Números de serie')).toBeDisabled();
    await user.click(within(dialog).getByLabelText('Pesable'));
    // El vencimiento se lleva por lote.
    await user.click(within(dialog).getByLabelText('Vencimiento'));
    expect(within(dialog).getByLabelText('Lotes')).toBeChecked();
    expect(within(dialog).getByRole('option', { name: /PEPS/ })).toBeDisabled();
    await user.click(within(dialog).getByRole('button', { name: 'Guardar' }));

    await waitFor(() => expect(router.state.location.pathname).toBe('/catalog/products/p-1'));
    expect(sent).toEqual([
      {
        type: 'stockable',
        baseUnit: 'kg',
        sku: 'QUE',
        name: 'Queso',
        categoryId: null,
        taxCategory: null,
        withholdingCategory: 'xx.goods',
        costingMethod: 'average',
        tracksLots: true,
        tracksSerials: false,
        tracksExpiry: true,
        isWeighable: true,
      },
    ]);
  });

  it('con solo lectura no ofrece cambiar nada ni ver precios', async () => {
    mockApi({ ...me, permissions: [permissions.productsRead] }, routes());
    renderApp('/catalog/products/p-1?tab=prices');

    expect(await screen.findByRole('heading', { level: 1, name: 'Camisa' }, slow)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Editar|Nuev|Agregar/ })).not.toBeInTheDocument();
    expect(screen.queryByRole('tab', { name: 'Precios' })).not.toBeInTheDocument();
    expect(screen.getByRole('tab', { name: 'General', selected: true })).toBeInTheDocument();
  });
});

describe('ficha de producto', () => {
  it('explica que no se pueden quitar los lotes con existencias', async () => {
    const sent: Record<string, unknown>[] = [];
    mockApi(me, routes({ 'PUT /catalog/products/p-1': capture(sent, problem(409, 'catalog.product.tracking_has_stock')) }));
    renderApp('/catalog/products/p-1');
    const user = userEvent.setup();

    await user.click(await screen.findByRole('button', { name: 'Editar' }, slow));
    const dialog = await screen.findByRole('dialog');
    await user.click(await within(dialog).findByLabelText('Lotes'));
    await user.click(within(dialog).getByRole('button', { name: 'Guardar' }));

    expect(await within(dialog).findByRole('alert')).toHaveTextContent('mientras haya existencias');
    expect(sent[0]).toMatchObject({ tracksLots: false, rowVersion: 5 });
  });

  it('agrega unidades: la caja pide el factor y la docena lo tiene fijo', async () => {
    const sent: Record<string, unknown>[] = [];
    mockApi(
      me,
      routes({
        'GET /catalog/products/p-1': () => [200, { ...detail, units: [] }],
        'PUT /catalog/products/p-1/uoms/box': capture(sent, [200, box]),
        'PUT /catalog/products/p-1/uoms/dozen': capture(sent, [200, box]),
      }),
    );
    renderApp('/catalog/products/p-1?tab=units');
    const user = userEvent.setup();

    await user.click(await screen.findByRole('button', { name: 'Agregar unidad' }, slow));
    let dialog = await screen.findByRole('dialog');
    await user.selectOptions(within(dialog).getByLabelText('Unidad'), 'Caja');
    expect(within(dialog).getByRole('button', { name: 'Guardar' })).toBeDisabled();
    await user.type(within(dialog).getByLabelText('Unidad por Caja'), '12');
    await user.click(within(dialog).getByRole('button', { name: 'Guardar' }));
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());

    await user.click(screen.getByRole('button', { name: 'Agregar unidad' }));
    dialog = await screen.findByRole('dialog');
    await user.selectOptions(within(dialog).getByLabelText('Unidad'), 'Docena');
    expect(within(dialog).getByText('La equivalencia entre Docena y Unidad es fija.')).toBeInTheDocument();
    await user.click(within(dialog).getByRole('button', { name: 'Guardar' }));

    await waitFor(() => expect(sent.map((s) => [s['factor'], s['rowVersion']])).toEqual([['12', null], [null, null]]));
  });

  it('las variantes siguientes llevan los atributos de la primera', async () => {
    const sent: Record<string, unknown>[] = [];
    mockApi(me, routes({ 'POST /catalog/products/p-1/variants': capture(sent, [200, medium]) }));
    renderApp('/catalog/products/p-1?tab=variants');
    const user = userEvent.setup();

    const table = await screen.findByRole('table', { name: 'Variantes' }, slow);
    expect(within(table).getAllByRole('columnheader').map((h) => h.textContent)).toEqual(['SKU', 'Talla', 'Color', 'Estado', 'Acciones']);
    await user.click(screen.getByRole('button', { name: 'Nueva variante' }));
    const dialog = await screen.findByRole('dialog');
    await user.type(within(dialog).getByLabelText('SKU'), 'CAM-L');
    await user.type(within(dialog).getByLabelText('Talla'), 'L');
    await user.type(within(dialog).getByLabelText('Color'), 'Azul');
    await user.click(within(dialog).getByRole('button', { name: 'Guardar' }));

    await waitFor(() =>
      expect(sent).toEqual([
        {
          sku: 'CAM-L',
          attributes: [
            { name: 'Talla', value: 'L' },
            { name: 'Color', value: 'Azul' },
          ],
          isActive: true,
          rowVersion: null,
        },
      ]),
    );
  });

  it('un kit cambia variantes por componentes, que se buscan sin ofrecer otros kits', async () => {
    const sent: Record<string, unknown>[] = [];
    const kit = { ...shirt, id: 'k-1', name: 'Combo', type: 'kit' };
    mockApi(
      me,
      routes({
        'GET /catalog/products/k-1': () => [200, { ...detail, product: kit, units: [], variants: [] }],
        'GET /catalog/products': () => page(shirt, kit),
        'PUT /catalog/products/k-1/components/p-1': capture(sent, [
          200,
          { componentId: 'p-1', sku: 'CAM', name: 'Camisa', quantity: '2', unit: 'box', rowVersion: 1 },
        ]),
      }),
    );
    renderApp('/catalog/products/k-1?tab=components');
    const user = userEvent.setup();

    await user.click(await screen.findByRole('button', { name: 'Agregar componente' }, slow));
    expect(screen.queryByRole('tab', { name: 'Variantes', hidden: true })).not.toBeInTheDocument();
    const dialog = await screen.findByRole('dialog');
    await within(dialog).findByRole('option', { name: 'CAM · Camisa' });
    expect(within(dialog).queryByRole('option', { name: /Combo/ })).not.toBeInTheDocument();
    await user.selectOptions(within(dialog).getByLabelText('Producto'), 'CAM · Camisa');
    await within(dialog).findByRole('option', { name: 'Caja' });
    await user.selectOptions(within(dialog).getByLabelText('Unidad'), 'Caja');
    await user.clear(within(dialog).getByLabelText('Cantidad'));
    await user.type(within(dialog).getByLabelText('Cantidad'), '2');
    await user.click(within(dialog).getByRole('button', { name: 'Guardar' }));

    await waitFor(() => expect(sent).toEqual([{ quantity: '2', unit: 'box', rowVersion: null }]));
  });

  it('consulta el precio de una caja y dice de dónde sale', async () => {
    const calls = mockApi(
      me,
      routes({
        'GET /catalog/prices/resolve': ({ url }) =>
          url.searchParams.get('unit') === 'box'
            ? [
                200,
                {
                  priceId: 'pr-1',
                  priceListId: 'l-1',
                  priceListName: 'General',
                  unitPrice: '600006.00000000',
                  currency: 'COP',
                  includesTax: true,
                  minQuantity: '10.000000',
                  pricedUnit: 'unit',
                  baseQuantity: '12.000000',
                },
              ]
            : problem(404, 'catalog.price.not_found'),
      }),
    );
    renderApp('/catalog/products/p-1?tab=prices');
    const user = userEvent.setup();

    const lookup = await screen.findByRole('region', { name: 'Consultar precio' }, slow);
    expect(await within(lookup).findByRole('alert')).toHaveTextContent('No hay un precio vigente');
    await user.selectOptions(within(lookup).getByLabelText('Unidad'), 'Caja');

    expect(await within(lookup).findByText(/600\.006/)).toHaveTextContent('por Caja · Impuestos incluidos');
    expect(within(lookup).getByText(/Lista General, precio por Unidad desde 10\. Saldrán 12 Unidad/)).toBeInTheDocument();
    // Sin permiso de terceros no se ofrece elegir cliente.
    expect(within(lookup).queryByLabelText('Cliente')).not.toBeInTheDocument();
    expect(calls.some((c) => c.startsWith('GET /parties'))).toBe(false);
  });
});

describe('listas de precios', () => {
  it('muestra los precios de la predeterminada y registra uno por caja', async () => {
    const sent: Record<string, unknown>[] = [];
    const calls = mockApi(me, routes({ 'POST /catalog/prices': capture(sent, [200, priceRow.price]) }));
    renderApp('/catalog/price-lists');
    const user = userEvent.setup();

    const row = await screen.findByRole('row', { name: /Camisa/ }, slow);
    expect(row).toHaveTextContent(/50\.000,5/);
    expect(row).toHaveTextContent(/Vigente/);
    expect(screen.getByText('Predeterminada en COP')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Registrar precio' }));
    const dialog = await screen.findByRole('dialog');
    await within(dialog).findByRole('option', { name: 'CAM · Camisa' });
    await user.selectOptions(within(dialog).getByLabelText('Producto'), 'CAM · Camisa');
    await within(dialog).findByRole('option', { name: 'Caja' });
    await user.selectOptions(within(dialog).getByLabelText('Por cada'), 'Caja');
    await user.type(within(dialog).getByLabelText('Precio (COP)'), '550000.5');
    await user.clear(within(dialog).getByLabelText('Rige desde'));
    await user.type(within(dialog).getByLabelText('Rige desde'), '2026-07-01');
    await user.click(within(dialog).getByRole('button', { name: 'Guardar' }));

    await waitFor(() =>
      expect(sent).toEqual([
        {
          priceListId: 'l-1',
          productId: 'p-1',
          unit: 'box',
          price: '550000.5',
          minQuantity: null,
          validFrom: '2026-07-01',
          validTo: null,
        },
      ]),
    );
    expect(calls.some((c) => c.startsWith('GET /catalog/prices?') && c.includes('priceListId=l-1'))).toBe(true);
  });

  it('anula un precio tras confirmarlo', async () => {
    const calls = mockApi(me, routes({ 'DELETE /catalog/prices/pr-1': ({ key }) => (key ? [204] : [400]) }));
    renderApp('/catalog/price-lists');
    const user = userEvent.setup();

    await user.click(await screen.findByRole('button', { name: /Anular el precio de Camisa/ }, slow));
    expect(calls).not.toContain('DELETE /catalog/prices/pr-1');
    await user.click(within(await screen.findByRole('dialog')).getByRole('button', { name: 'Anular' }));
    await waitFor(() => expect(calls).toContain('DELETE /catalog/prices/pr-1'));
  });

  it('crea la primera lista como predeterminada', async () => {
    const sent: Record<string, unknown>[] = [];
    mockApi(
      me,
      routes({
        'GET /catalog/price-lists': () => [200, { items: [], currencies: ['COP'] }],
        'POST /catalog/price-lists': capture(sent, [200, list]),
      }),
    );
    renderApp('/catalog/price-lists');
    const user = userEvent.setup();

    expect(await screen.findByText('Aún no hay listas de precios.', {}, slow)).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Nueva lista' }));
    const dialog = await screen.findByRole('dialog');
    await user.type(within(dialog).getByLabelText('Nombre'), 'General');
    await user.click(within(dialog).getByRole('button', { name: 'Guardar' }));

    await waitFor(() =>
      expect(sent).toEqual([{ name: 'General', currency: 'COP', pricesIncludeTax: false, isDefault: true, validFrom: null, validTo: null }]),
    );
  });
});

describe('unidades y categorías', () => {
  it('agrupa las unidades y agrega una propia', async () => {
    const sent: Record<string, unknown>[] = [];
    mockApi(me, routes({ 'POST /catalog/uoms': capture(sent, [200, unit('caja_24', 'Caja de 24', 'unit', '24', 0, 'u-1')]) }));
    renderApp('/catalog/units');
    const user = userEvent.setup();

    const table = await screen.findByRole('table', { name: 'Unidades de medida' }, slow);
    expect(within(table).getByRole('row', { name: /Docena/ })).toHaveTextContent('12 Unidad');
    expect(within(table).getByRole('row', { name: /Caja/ })).toHaveTextContent('Depende del producto');
    expect(within(table).queryByRole('button')).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Nueva unidad' }));
    const dialog = await screen.findByRole('dialog');
    await user.type(within(dialog).getByLabelText('Nombre'), 'Caja de 24');
    await user.type(within(dialog).getByLabelText('Código'), 'caja_24');
    await user.type(within(dialog).getByLabelText('Cuántas veces Unidad'), '24');
    await user.click(within(dialog).getByRole('button', { name: 'Guardar' }));

    await waitFor(() => expect(sent).toEqual([{ code: 'caja_24', name: 'Caja de 24', category: 'unit', factor: '24', decimals: '0' }]));
  });
});
