import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { permissions, type PurchaseSummary, type ReceivableLine } from './api';
import type { CurrentIdentity } from '@/shared/auth/me';
import { mockApi, problem, renderApp, type Handler } from '@/test/app';
import { toastStore } from '@/shared/ui/toast-store';

const toasts = () => toastStore.get().map((x) => x.title);

const me: CurrentIdentity = {
  userId: 'sub-1',
  tenantId: 't-1',
  username: 'bodega@example.com',
  email: 'bodega@example.com',
  displayName: 'Bodega',
  language: 'es-CO',
  timeZone: 'America/Bogota',
  permissions: Object.values(permissions),
  modules: ['purchasing'],
  features: [],
  flags: [],
};

const context: Record<string, Handler> = {
  'GET /organization/context': () => [
    200,
    {
      companies: [{ id: 'c-1', legalName: 'Empresa', baseCurrency: 'COP', isActive: true }],
      branches: [{ id: 'b-1', companyId: 'c-1', code: 'BOG', name: 'Bogotá', timeZone: 'America/Bogota', isActive: true }],
      warehouses: [{ id: 'w-a', branchId: 'b-1', code: 'A1', name: 'Principal', type: 'normal', isActive: true }],
    },
  ],
};

const order = {
  id: 'o-1', type: 'purchasing.order', status: 'issued', companyId: 'c-1', branchId: 'b-1', supplierId: 's-1', number: 'OC-7',
  documentDate: '2026-12-18', issuedAt: '2026-12-18T15:00:00Z', currency: 'COP', baseCurrency: 'COP', exchangeRate: '1',
  subtotal: '120000', discountTotal: '0', netTotal: '120000', taxTotal: '0', withholdingTotal: '0', total: '120000',
  payableTotal: '120000', baseTotal: '120000', rowVersion: 3, supplierName: 'Lácteos del Valle', ordered: '48', received: '12', pendingLines: 1,
} as PurchaseSummary;

/** Solo con la sucursal ya cargada: antes, la tabla se vuelve a montar y el clic caería en una fila que ya no está. */
const listOf = (item: object): Handler => ({ url }) => [200, { items: url.searchParams.get('branchId') === 'b-1' ? [item] : [], nextCursor: null }];
const pendingOrders = listOf(order);

const yogurt = (pending: number): ReceivableLine => ({
  lineId: 'ol-1', lineNumber: 1, description: 'Yogur 200 g', unit: 'unit', quantity: '48', done: String(48 - pending), pending: String(pending),
});

describe('Pendientes por recibir', () => {
  it('lista las órdenes de la sucursal con su avance y abre la recepción rápida', async () => {
    mockApi(me, { ...context, 'GET /purchasing/orders/pending-receipts': pendingOrders, 'GET /purchasing/orders/o-1/receivable': () => [200, [yogurt(36)]] });
    const user = userEvent.setup();
    const router = renderApp('/purchasing/pending-receipts');

    const row = (await screen.findByText('OC-7')).closest('tr')!;
    expect(within(row).getByText('Lácteos del Valle')).toBeVisible();
    expect(within(row).getByText('25 %')).toBeVisible();

    await user.click(within(row).getByRole('link', { name: 'Recibir la orden OC-7' }));
    await waitFor(() => expect(router.state.location.pathname).toBe('/purchasing/quick-receipt'));
    expect(router.state.location.search).toEqual({ order: 'o-1' });
    expect(await screen.findByLabelText('Cantidad a recibir de 1 · Yogur 200 g')).toBeVisible();
  });
});

describe('Recepción rápida', () => {
  it('cada lectura suma el empaque leído, pide el lote y emite la recepción con Ctrl+Enter', async () => {
    let pending = 36;
    const received: { body: unknown; key: boolean }[] = [];
    mockApi(me, {
      ...context,
      'GET /purchasing/orders/pending-receipts': pendingOrders,
      'GET /purchasing/orders/o-1/receivable': () => [200, [yogurt(pending)]],
      'GET /purchasing/orders/o-1/scan': ({ url }) =>
        url.searchParams.get('code') === '7709990001112'
          ? [200, { orderLineId: 'ol-1', lineNumber: 1, productId: 'p-1', description: 'Yogur 200 g', unit: 'unit', quantityPerScan: '12', pending: String(pending), tracksLots: true, tracksExpiry: true, tracksSerials: false }]
          : problem(404, 'purchasing.scan.not_in_order', { args: { code: url.searchParams.get('code') } }),
      'POST /purchasing/receipts/from-order': ({ body, key }) => {
        received.push({ body, key: key !== null });
        pending -= 24;
        return [201, { header: { ...order, id: 'r-1', type: 'purchasing.receipt', number: 'REC-3' } }];
      },
    });
    const user = userEvent.setup();
    renderApp('/purchasing/quick-receipt?order=o-1');

    const scan = await screen.findByLabelText('Código de barras');
    await waitFor(() => expect(scan).toHaveFocus());

    await user.type(scan, '0000{Enter}');
    expect(await screen.findByText('El código 0000 no corresponde a ninguna línea pendiente de la orden.')).toBeVisible();

    await user.clear(scan);
    await user.type(scan, '7709990001112{Enter}');
    const quantity = screen.getByLabelText('Cantidad a recibir de 1 · Yogur 200 g');
    await waitFor(() => expect(quantity).toHaveValue('12'));
    // El producto maneja lotes: tras leerlo queda listo para escribir el lote.
    const lot = screen.getByLabelText('Lote de 1 · Yogur 200 g');
    await waitFor(() => expect(lot).toHaveFocus());
    await user.type(lot, 'L-77');
    await user.type(screen.getByLabelText('Vencimiento de 1 · Yogur 200 g'), '2027-03-31');

    await user.click(scan);
    await user.type(scan, '7709990001112{Enter}');
    await waitFor(() => expect(quantity).toHaveValue('24'));
    await waitFor(() => expect(scan).toHaveFocus());

    await user.keyboard('{Control>}{Enter}{/Control}');
    await waitFor(() => expect(toasts()).toContain('Recepción REC-3 emitida: la mercancía entró al inventario.'));
    expect(received).toEqual([
      {
        body: { orderId: 'o-1', issue: true, lines: [{ orderLineId: 'ol-1', quantity: '24', lotNumber: 'L-77', expiresOn: '2027-03-31', serials: null }] },
        key: true,
      },
    ]);
    // Lo pendiente se vuelve a leer y la pantalla queda lista para la siguiente lectura.
    expect(await screen.findByText('12 unit')).toBeVisible();
    expect(quantity).toHaveValue('');
  });

  it('avisa cuando la cantidad supera lo pendiente y no deja recibir sin cantidades', async () => {
    mockApi(me, { ...context, 'GET /purchasing/orders/pending-receipts': pendingOrders, 'GET /purchasing/orders/o-1/receivable': () => [200, [yogurt(6)]] });
    const user = userEvent.setup();
    renderApp('/purchasing/quick-receipt?order=o-1');

    const quantity = await screen.findByLabelText('Cantidad a recibir de 1 · Yogur 200 g');
    expect(screen.getByRole('button', { name: 'Recibir 0 líneas' })).toBeDisabled();
    await user.type(quantity, '7');
    expect(screen.getByText('Supera lo pendiente (6 unit).')).toBeVisible();
    expect(screen.getByRole('button', { name: 'Recibir 1 línea' })).toBeEnabled();
  });

  it('elige la orden de la lista de pendientes de la sucursal', async () => {
    mockApi(me, { ...context, 'GET /purchasing/orders/pending-receipts': pendingOrders, 'GET /purchasing/orders/o-1/receivable': () => [200, [yogurt(36)]] });
    const user = userEvent.setup();
    const router = renderApp('/purchasing/quick-receipt');

    const select = await screen.findByLabelText('Orden de compra');
    await screen.findByRole('option', { name: 'OC-7 · Lácteos del Valle' });
    await user.selectOptions(select, 'o-1');
    await waitFor(() => expect(router.state.location.search).toEqual({ order: 'o-1' }));
    expect(await screen.findByText('36 unit')).toBeVisible();
  });
});

const suppliers: Handler = () => [
  200,
  {
    items: [{ id: 's-1', companyId: null, kind: 'organization', idType: 'tax_id', idNumber: '800200', idCheckDigit: null, displayName: 'Lácteos del Valle', tradeName: null, isActive: true, roles: ['supplier'] }],
    nextCursor: null,
  },
];

const cheese = {
  productId: 'p-9', sku: 'QUESO', name: 'Queso campesino', type: 'stockable', unit: 'unit', baseUnit: 'unit',
  tracksLots: true, tracksExpiry: true, tracksSerials: false, byBarcode: true,
};
const freight = {
  productId: 'p-f', sku: 'FLETE', name: 'Flete', type: 'service', unit: 'unit', baseUnit: 'unit',
  tracksLots: false, tracksExpiry: false, tracksSerials: false, byBarcode: false,
};
const lookup: Handler = ({ url }) => [200, url.searchParams.get('q') === '7701112223334' ? [cheese] : url.searchParams.get('q') === 'flete' ? [freight] : []];

const saved = (body: Record<string, unknown>, status: string, number: string | null) => ({
  header: { ...order, id: 'd-9', status, number, total: '76000' },
  lines: [],
  body,
});

async function chooseSupplier(user: ReturnType<typeof userEvent.setup>) {
  const select = await screen.findByLabelText('Proveedor');
  await screen.findByRole('option', { name: 'Lácteos del Valle · 800200' });
  await user.selectOptions(select, 's-1');
}

describe('Compra directa', () => {
  it('lleva proveedor, factura del proveedor, lote y vencimiento, y emite dando entrada al inventario', async () => {
    const posted: { body: unknown; key: boolean }[] = [];
    mockApi(me, {
      ...context,
      'GET /parties': suppliers,
      'GET /purchasing/products/lookup': lookup,
      'GET /purchasing/invoices': () => [200, { items: [], nextCursor: null }],
      'POST /purchasing/invoices': ({ body, key }) => {
        posted.push({ body, key: key !== null });
        return [201, saved(body as Record<string, unknown>, 'issued', 'FP-4')];
      },
    });
    const user = userEvent.setup();
    const router = renderApp('/purchasing/invoices/new');

    await chooseSupplier(user);
    await user.type(screen.getByLabelText('N.º factura del proveedor'), 'FV-889');
    const search = screen.getByLabelText('Producto: código de barras, SKU o nombre');
    await user.type(search, '7701112223334{Enter}');
    await user.type(search, 'flete{Enter}');

    const issue = screen.getByRole('button', { name: 'Emitir y dar entrada' });
    expect(issue).toBeDisabled();
    await user.clear(screen.getByLabelText('Cantidad de QUESO · Queso campesino'));
    await user.type(screen.getByLabelText('Cantidad de QUESO · Queso campesino'), '10');
    await user.type(screen.getByLabelText('Precio unitario de QUESO · Queso campesino'), '8000');
    await user.type(screen.getByLabelText('Lote de QUESO · Queso campesino'), 'Q-9');
    await user.type(screen.getByLabelText('Vencimiento de QUESO · Queso campesino'), '2027-02-28');
    await user.type(screen.getByLabelText('Precio unitario de FLETE · Flete'), '50000');
    expect(screen.queryByLabelText('Lote de FLETE · Flete')).toBeNull();

    await user.click(issue);
    await waitFor(() => expect(toasts()).toContain('Factura FP-4 emitida: la mercancía entró al inventario.'));
    expect(posted).toEqual([
      {
        body: {
          branchId: 'b-1', supplierId: 's-1', warehouseId: 'w-a', notes: null, supplierNumber: 'FV-889', supplierDate: null, issue: true,
          lines: [
            { productId: 'p-9', quantity: '10', unit: 'unit', unitPrice: '8000', discountPercent: '0', lotNumber: 'Q-9', expiresOn: '2027-02-28' },
            { productId: 'p-f', quantity: '1', unit: 'unit', unitPrice: '50000', discountPercent: '0' },
          ],
        },
        key: true,
      },
    ]);
    await waitFor(() => expect(router.state.location.pathname).toBe('/purchasing/invoices'));
  });
});

describe('Orden de compra', () => {
  it('si requiere aprobación queda en borrador y se solicita desde la misma pantalla', async () => {
    const requested: unknown[] = [];
    mockApi(me, {
      ...context,
      'GET /parties': suppliers,
      'GET /purchasing/products/lookup': lookup,
      'GET /purchasing/orders': () => [200, { items: [], nextCursor: null }],
      'POST /purchasing/orders': () =>
        problem(409, 'purchasing.order.approval_required', { args: { amount: '9000000', currency: 'COP', rules: 'big_orders', documentId: 'o-9' } }),
      'POST /purchasing/orders/o-9/approvals': ({ body }) => {
        requested.push(body);
        return [201, { id: 'a-1', documentId: 'o-9', status: 'pending' }];
      },
    });
    const user = userEvent.setup();
    renderApp('/purchasing/orders/new');

    await chooseSupplier(user);
    await user.type(screen.getByLabelText('Producto: código de barras, SKU o nombre'), '7701112223334{Enter}');
    await user.type(await screen.findByLabelText('Precio unitario de QUESO · Queso campesino'), '9000000');
    expect(screen.queryByLabelText('Lote de QUESO · Queso campesino')).toBeNull();
    await user.click(screen.getByRole('button', { name: 'Emitir orden' }));

    expect(await screen.findByText(/requiere aprobación \(big_orders\)/)).toBeVisible();
    await user.click(screen.getByRole('button', { name: 'Solicitar aprobación' }));
    await waitFor(() => expect(toasts()).toContain('Aprobación solicitada.'));
    expect(requested).toEqual([{ note: null }]);
  });
});

describe('Facturar recepciones', () => {
  it('toma las recepciones del proveedor y factura lo pendiente con el precio cobrado', async () => {
    const posted: unknown[] = [];
    mockApi(me, {
      ...context,
      'GET /parties': suppliers,
      'GET /purchasing/receipts': ({ url }) => [
        200,
        { items: url.searchParams.get('supplierId') === 's-1' && url.searchParams.get('status') === 'issued' ? [{ ...order, id: 'r-1', number: 'REC-3' }] : [], nextCursor: null },
      ],
      'GET /purchasing/receipts/r-1/invoiceable': () => [200, [{ lineId: 'rl-1', lineNumber: 1, description: 'Yogur 200 g', unit: 'unit', quantity: '24', done: '0', pending: '24' }]],
      'GET /purchasing/invoices': () => [200, { items: [], nextCursor: null }],
      'POST /purchasing/invoices/from-receipts': ({ body }) => {
        posted.push(body);
        return [201, { header: { ...order, id: 'i-1', number: 'FP-5' } }];
      },
    });
    const user = userEvent.setup();
    renderApp('/purchasing/invoices/from-receipts');

    await chooseSupplier(user);
    await user.click(await screen.findByRole('checkbox', { name: /REC-3/ }));
    const quantity = await screen.findByLabelText('Cantidad a facturar de Yogur 200 g');
    expect(quantity).toHaveValue('24');
    await user.clear(quantity);
    await user.type(quantity, '20');
    await user.type(screen.getByLabelText('Precio facturado de Yogur 200 g'), '2510');
    await user.type(screen.getByLabelText('N.º factura del proveedor'), 'FV-900');
    await user.click(screen.getByRole('button', { name: 'Emitir factura' }));

    await waitFor(() => expect(toasts()).toContain('Factura FP-5 emitida.'));
    expect(posted).toEqual([
      { receiptIds: ['r-1'], supplierNumber: 'FV-900', supplierDate: null, lines: [{ receiptLineId: 'rl-1', quantity: '20', unitPrice: '2510' }], issue: true },
    ]);
  });
});

describe('Aprobaciones de compra', () => {
  it('aprueba la orden pendiente', async () => {
    const decided: unknown[] = [];
    mockApi(me, {
      ...context,
      'GET /purchasing/approvals': () => [
        200,
        {
          items: [{
            id: 'a-1', documentId: 'o-9', requestedAmount: '9000000', currency: 'COP', rules: 'big_orders', status: 'pending', requestedBy: 'u-2',
            requestedAt: '2026-12-20T15:00:00Z', decidedBy: null, decidedAt: null, note: null, rowVersion: 1,
            context: { documentNumber: null, documentTotal: '9000000', documentCurrency: 'COP', supplierName: 'Lácteos del Valle', requestedByName: 'Comprador' },
          }],
          nextCursor: null,
        },
      ],
      'POST /purchasing/approvals/a-1/approve': ({ body }) => {
        decided.push(body);
        return [200, { id: 'a-1', status: 'approved' }];
      },
    });
    const user = userEvent.setup();
    renderApp('/purchasing/approvals');

    await user.click(await screen.findByRole('button', { name: /^Aprobar .*Lácteos del Valle$/ }));
    await waitFor(() => expect(toasts()).toContain('Orden aprobada: ya se puede emitir.'));
    expect(decided).toEqual([{ note: null, rowVersion: 1 }]);
  });
});

describe('Búsqueda de productos al comprar', () => {
  it('muestra lo que coincide mientras se escribe y agrega el que se elige', async () => {
    const searched: string[] = [];
    mockApi(me, {
      ...context,
      'GET /parties': suppliers,
      'GET /purchasing/products/lookup': ({ url }) => {
        searched.push(url.searchParams.get('q') ?? '');
        return [200, url.searchParams.get('q') === 'que' ? [{ ...cheese, byBarcode: false }, { ...cheese, productId: 'p-10', sku: 'QUESO2', name: 'Queso doble crema', byBarcode: false }] : []];
      },
    });
    const user = userEvent.setup();
    renderApp('/purchasing/orders/new');

    await user.type(await screen.findByLabelText('Producto: código de barras, SKU o nombre'), 'que');
    const results = await screen.findByRole('list', { name: 'Productos encontrados' });
    await user.click(within(results).getByRole('button', { name: /QUESO2 · Queso doble crema/ }));

    expect(await screen.findByLabelText('Cantidad de QUESO2 · Queso doble crema')).toHaveValue('1');
    expect(screen.getByLabelText('Producto: código de barras, SKU o nombre')).toHaveValue('');
    expect(screen.queryByRole('list', { name: 'Productos encontrados' })).toBeNull();
    expect(searched).not.toContain('q');
  });
});

const draftOrder = { ...order, id: 'o-5', status: 'draft', number: null, issuedAt: null, total: '119000', subtotal: '120000', discountTotal: '1000', rowVersion: 4 };
const orderLine = {
  id: 'ol-5', lineNumber: 1, productId: 'p-9', variantId: null, description: 'Queso campesino', quantity: '10', unit: 'unit', quantityBase: '10',
  unitPrice: '12000', discountPercent: '0.8333', net: '119000', taxTotal: '0', total: '119000', taxCategory: null, warehouseId: 'w-a',
  locationId: null, lotNumber: null, expiresOn: null, serials: [], sourceLineId: null, cost: null, match: null,
};
const orderDocument = (header: typeof draftOrder, extra: Record<string, unknown> = {}) => ({
  header, notes: 'Entregar en la mañana', statusReason: null, supplierNumber: null, supplierDate: null, correctedDocumentId: null,
  correctedNumber: null, reason: null, lines: [orderLine], taxes: [], approvals: [], pending: null, ...extra,
});

describe('Detalle y edición de la orden de compra', () => {
  it('al abrir la orden muestra proveedor, líneas, totales y aprobaciones', async () => {
    mockApi(me, {
      ...context,
      'GET /purchasing/orders': () => [200, { items: [{ ...order, quantity: '1250' }], nextCursor: null }],
      'GET /purchasing/orders/o-1': () => [
        200,
        orderDocument(order as unknown as typeof draftOrder, {
          pending: [{ lineId: 'ol-5', lineNumber: 1, quantity: '10', done: '4', pending: '6' }],
          approvals: [{ id: 'a-1', documentId: 'o-1', requestedAmount: '120000', currency: 'COP', rules: 'big_orders', status: 'approved', requestedBy: 'u-2',
            requestedAt: '2026-12-18T14:00:00Z', decidedBy: 'u-3', decidedAt: '2026-12-18T14:30:00Z', note: null, rowVersion: 2 }],
        }),
      ],
    });
    const user = userEvent.setup();
    renderApp('/purchasing/orders');

    expect(await screen.findByRole('columnheader', { name: 'Unidades' })).toBeVisible();
    expect(await screen.findByRole('cell', { name: /^1[.,]250$/ })).toBeVisible();
    await user.click(await screen.findByRole('cell', { name: 'OC-7' }));
    const dialog = await screen.findByRole('dialog', { name: 'Orden de compra' });
    expect(await within(dialog).findByText('Queso campesino')).toBeVisible();
    expect(within(dialog).getByText('Lácteos del Valle')).toBeVisible();
    expect(within(dialog).getByText('Entregar en la mañana')).toBeVisible();
    expect(within(dialog).getByRole('columnheader', { name: 'Recibido' })).toBeVisible();
    expect(within(dialog).getByText('Aprobadas')).toBeVisible();
    // Emitida: ni se edita ni se emite otra vez.
    expect(within(dialog).queryByRole('link', { name: 'Editar' })).toBeNull();
    expect(within(dialog).queryByRole('button', { name: 'Emitir' })).toBeNull();
  });

  it('edita el borrador: carga lo guardado y lo reemplaza con su versión', async () => {
    const replaced: unknown[] = [];
    mockApi(me, {
      ...context,
      'GET /parties': suppliers,
      'GET /purchasing/orders': listOf(draftOrder),
      'GET /purchasing/orders/o-5': () => [200, orderDocument(draftOrder)],
      'PUT /purchasing/orders/o-5': ({ body, key }) => {
        replaced.push({ body, key: key !== null });
        return [200, orderDocument({ ...draftOrder, rowVersion: 5 })];
      },
    });
    const user = userEvent.setup();
    const router = renderApp('/purchasing/orders');

    await user.click((await screen.findAllByRole('cell', { name: 'Borrador' }))[0]!);
    const dialog = await screen.findByRole('dialog', { name: 'Orden de compra' });
    await user.click(await within(dialog).findByRole('link', { name: 'Editar' }));

    const quantity = await screen.findByLabelText('Cantidad de Queso campesino');
    expect(quantity).toHaveValue('10');
    expect(screen.getByLabelText('Notas')).toHaveValue('Entregar en la mañana');
    await user.clear(quantity);
    await user.type(quantity, '12');
    await user.click(screen.getByRole('button', { name: 'Guardar cambios' }));

    await waitFor(() => expect(toasts()).toContain('Cambios guardados.'));
    expect(replaced).toEqual([
      {
        body: {
          branchId: 'b-1', supplierId: 's-1', warehouseId: 'w-a', notes: 'Entregar en la mañana', rowVersion: 4, documentDate: '2026-12-18',
          lines: [{ productId: 'p-9', quantity: '12', unit: 'unit', unitPrice: '12000', discountPercent: '0.8333' }],
        },
        key: true,
      },
    ]);
    await waitFor(() => expect(router.state.location.pathname).toBe('/purchasing/orders'));
  });

  it('guardar y emitir el borrador emite con la versión que dejó el guardado', async () => {
    const issued: unknown[] = [];
    mockApi(me, {
      ...context,
      'GET /parties': suppliers,
      'GET /purchasing/orders': () => [200, { items: [], nextCursor: null }],
      'GET /purchasing/orders/o-5': () => [200, orderDocument(draftOrder)],
      'PUT /purchasing/orders/o-5': () => [200, orderDocument({ ...draftOrder, rowVersion: 5 })],
      'POST /purchasing/orders/o-5/issue': ({ body }) => {
        issued.push(body);
        return [200, orderDocument({ ...draftOrder, status: 'issued', number: 'OC-8', rowVersion: 6 } as unknown as typeof draftOrder)];
      },
    });
    const user = userEvent.setup();
    renderApp('/purchasing/orders/o-5/edit');

    await user.click(await screen.findByRole('button', { name: 'Emitir orden' }));
    await waitFor(() => expect(toasts()).toContain('Orden OC-8 emitida.'));
    expect(issued).toEqual([{ rowVersion: 5 }]);
  });

  it('una orden emitida no se edita', async () => {
    mockApi(me, { ...context, 'GET /purchasing/orders/o-1': () => [200, orderDocument(order as unknown as typeof draftOrder)] });
    renderApp('/purchasing/orders/o-1/edit');

    expect(await screen.findByText(/Solo se puede editar una orden en borrador/)).toBeVisible();
    expect(screen.queryByRole('button', { name: 'Guardar cambios' })).toBeNull();
  });
});

const draftInvoice = { ...draftOrder, id: 'i-5', type: 'purchasing.invoice', documentDate: null };
const invoiceDocument = (header: object = {}, lines: object[] = [{ ...orderLine, lotNumber: 'Q-9', expiresOn: '2027-02-28' }]) =>
  orderDocument({ ...draftInvoice, ...header }, {
    notes: null, supplierNumber: 'FV-889', supplierDate: '2026-12-17', lines,
  });

describe('Edición de la factura de proveedor en borrador', () => {
  it('se abre desde el detalle con lo guardado, lote y vencimiento incluidos, y se guarda sin emitir', async () => {
    const replaced: unknown[] = [];
    mockApi(me, {
      ...context,
      'GET /parties': suppliers,
      'GET /purchasing/invoices': listOf(draftInvoice),
      'GET /purchasing/invoices/i-5': () => [200, invoiceDocument()],
      'PUT /purchasing/invoices/i-5': ({ body, key }) => {
        replaced.push({ body, key: key !== null });
        return [200, invoiceDocument({ rowVersion: 5 })];
      },
    });
    const user = userEvent.setup();
    const router = renderApp('/purchasing/invoices');

    await user.click((await screen.findAllByRole('cell', { name: 'Borrador' }))[0]!);
    const dialog = await screen.findByRole('dialog', { name: 'Factura de proveedor' });
    await user.click(await within(dialog).findByRole('link', { name: 'Editar' }));

    expect(await screen.findByRole('heading', { name: 'Editar factura de proveedor' })).toBeVisible();
    const number = screen.getByLabelText('N.º factura del proveedor');
    expect(number).toHaveValue('FV-889');
    expect(screen.getByLabelText('Vencimiento de Queso campesino')).toHaveValue('2027-02-28');
    const lot = screen.getByLabelText('Lote de Queso campesino');
    expect(lot).toHaveValue('Q-9');
    await user.clear(number);
    await user.type(number, 'FV-890');
    await user.clear(lot);
    await user.type(lot, 'Q-10');
    await user.click(screen.getByRole('button', { name: 'Guardar cambios' }));

    await waitFor(() => expect(toasts()).toContain('Cambios guardados.'));
    expect(replaced).toEqual([
      {
        body: {
          branchId: 'b-1', supplierId: 's-1', warehouseId: 'w-a', notes: null, supplierNumber: 'FV-890', supplierDate: '2026-12-17', rowVersion: 4,
          lines: [
            { productId: 'p-9', quantity: '10', unit: 'unit', unitPrice: '12000', discountPercent: '0.8333', lotNumber: 'Q-10', expiresOn: '2027-02-28' },
          ],
        },
        key: true,
      },
    ]);
    await waitFor(() => expect(router.state.location.pathname).toBe('/purchasing/invoices'));
  });

  it('conserva la variante, el almacén de cada línea, la fecha y la moneda que la pantalla no captura', async () => {
    const replaced: Record<string, unknown>[] = [];
    const header = { documentDate: '2026-12-15', currency: 'USD' };
    mockApi(me, {
      ...context,
      'GET /parties': suppliers,
      'GET /purchasing/invoices': () => [200, { items: [], nextCursor: null }],
      'GET /purchasing/invoices/i-5': () => [
        200,
        invoiceDocument(header, [
          { ...orderLine, id: 'l-1', productId: 'p-f', description: 'Flete', warehouseId: null },
          { ...orderLine, id: 'l-2', productId: 'p-padre', variantId: 'p-roja', description: 'Camisa roja' },
          { ...orderLine, id: 'l-3', productId: 'p-8', description: 'Taladro', quantity: '2', warehouseId: 'w-b', serials: ['S1', 'S2'] },
        ]),
      ],
      'PUT /purchasing/invoices/i-5': ({ body }) => {
        replaced.push(body as Record<string, unknown>);
        return [200, invoiceDocument({ ...header, rowVersion: 5 })];
      },
    });
    const user = userEvent.setup();
    renderApp('/purchasing/invoices/i-5/edit');

    expect(await screen.findByLabelText('Series de Taladro')).toHaveValue('S1 S2');
    expect(screen.queryByLabelText('Lote de Flete')).toBeNull();
    await user.click(screen.getByRole('button', { name: 'Guardar cambios' }));

    await waitFor(() => expect(replaced).toHaveLength(1));
    const line = { unit: 'unit', unitPrice: '12000', discountPercent: '0.8333' };
    expect(replaced[0]).toMatchObject({ documentDate: '2026-12-15', currency: 'USD', warehouseId: 'w-a' });
    expect(replaced[0]!['lines']).toEqual([
      { ...line, productId: 'p-f', quantity: '10' },
      { ...line, productId: 'p-roja', quantity: '10' },
      { ...line, productId: 'p-8', quantity: '2', serials: ['S1', 'S2'], warehouseId: 'w-b' },
    ]);
  });

  it('si se guarda pero no se emite, el siguiente intento parte de la versión guardada', async () => {
    const versions: unknown[] = [];
    let version = 4;
    mockApi(me, {
      ...context,
      'GET /parties': suppliers,
      'GET /purchasing/invoices': () => [200, { items: [], nextCursor: null }],
      'GET /purchasing/invoices/i-5': () => [200, invoiceDocument()],
      'PUT /purchasing/invoices/i-5': ({ body }) => {
        versions.push((body as { rowVersion: number }).rowVersion);
        version += 1;
        return [200, invoiceDocument({ rowVersion: version })];
      },
      'POST /purchasing/invoices/i-5/issue': () =>
        version === 5
          ? problem(409, 'purchasing.invoice.supplier_number_duplicated', { args: { number: 'FV-889' } })
          : [200, invoiceDocument({ status: 'issued', number: 'FP-6', rowVersion: 7 })],
    });
    const user = userEvent.setup();
    renderApp('/purchasing/invoices/i-5/edit');

    const issue = await screen.findByRole('button', { name: 'Emitir y dar entrada' });
    await user.click(issue);
    expect(await screen.findByRole('alert')).toBeVisible();
    await user.type(screen.getByLabelText('N.º factura del proveedor'), '-A');
    await user.click(issue);

    await waitFor(() => expect(toasts()).toContain('Factura FP-6 emitida: la mercancía entró al inventario.'));
    expect(versions).toEqual([4, 5]);
  });

  it('no se edita emitida ni cuando sus líneas vienen de una recepción', async () => {
    mockApi(me, {
      ...context,
      'GET /purchasing/invoices': listOf(draftInvoice),
      'GET /purchasing/invoices/i-1': () => [200, invoiceDocument({ id: 'i-1', status: 'issued', number: 'FP-1' })],
      'GET /purchasing/invoices/i-5': () => [200, invoiceDocument({}, [{ ...orderLine, sourceLineId: 'rl-1' }])],
    });
    const user = userEvent.setup();
    const router = renderApp('/purchasing/invoices/i-1/edit');
    expect(await screen.findByText(/Solo se puede editar una factura en borrador/)).toBeVisible();
    await user.click(screen.getByRole('link', { name: 'Volver a las facturas' }));
    await waitFor(() => expect(router.state.location.pathname).toBe('/purchasing/invoices'));

    await user.click((await screen.findAllByRole('cell', { name: 'Borrador' }))[0]!);
    const dialog = await screen.findByRole('dialog', { name: 'Factura de proveedor' });
    expect(await within(dialog).findByRole('button', { name: 'Emitir' })).toBeVisible();
    expect(within(dialog).queryByRole('link', { name: 'Editar' })).toBeNull();

    await router.navigate({ to: '/purchasing/invoices/$id/edit', params: { id: 'i-5' } });
    expect(await screen.findByText(/vienen de otro documento/)).toBeVisible();
    expect(screen.queryByRole('button', { name: 'Guardar cambios' })).toBeNull();
  });
});
