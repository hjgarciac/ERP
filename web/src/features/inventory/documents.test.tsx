import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { permissions, type Adjustment, type Count, type Period, type Transfer } from './api';
import type { CurrentIdentity } from '@/shared/auth/me';
import { setOrgSelection } from '@/shared/layout/org';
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
  modules: ['inventory', 'catalog'],
  features: [],
  flags: [],
};

const warehouse = (id: string, code: string, type = 'normal') => ({ id, branchId: 'b-1', code, name: code, type, isActive: true });
const context: Record<string, Handler> = {
  'GET /organization/context': () => [
    200,
    {
      companies: [{ id: 'c-1', legalName: 'Empresa', baseCurrency: 'COP', isActive: true }],
      branches: [{ id: 'b-1', companyId: 'c-1', code: 'BOG', name: 'Bogotá', timeZone: 'America/Bogota', isActive: true }],
      warehouses: [warehouse('w-a', 'A1'), warehouse('w-b', 'B1'), warehouse('w-t', 'TR', 'transit')],
    },
  ],
  'GET /catalog/uoms': () => [200, { items: [{ code: 'unit', name: 'Unidad' }], categories: [] }],
};

const count: Count = {
  id: 'k-1',
  companyId: 'c-1',
  warehouseId: 'w-a',
  locationId: null,
  categoryId: null,
  status: 'counting',
  countDate: '2026-12-15',
  frozenAt: '2026-12-15T14:00:00Z',
  notes: null,
  adjustmentId: null,
  lineCount: 1,
  countedLines: 0,
  lines: [
    {
      id: 'l-1', productId: 'p-1', sku: 'LECHE', productName: 'Leche entera', unit: 'unit', locationId: null, locationCode: null, lotNumber: null,
      theoretical: '10.000000', counted: null, difference: null,
    },
  ],
  rowVersion: 1,
};

describe('Conteo físico', () => {
  it('suma lo que escanea el lector de código de barras al pulsar Enter', async () => {
    const sent: unknown[] = [];
    let counted = 0;
    mockApi(me, {
      ...context,
      'GET /inventory/counts/k-1': () => [
        200,
        { ...count, lines: [{ ...count.lines[0], counted: counted ? String(counted) : null }] },
      ],
      'POST /inventory/counts/k-1/captures': ({ body, key }) => {
        sent.push({ body, key: Boolean(key) });
        counted += 1;
        return [200, { lineId: 'l-1', productId: 'p-1', sku: 'LECHE', productName: 'Leche entera', unit: 'unit', locationId: null, counted: String(counted) }];
      },
    });
    const user = userEvent.setup();
    renderApp('/inventory/counts/k-1');

    const code = await screen.findByLabelText('Código de barras');
    await user.type(code, '7701234567890{Enter}');
    await screen.findByText('LECHE · Leche entera: contado 1');
    await user.type(code, '7701234567890{Enter}');

    await screen.findByText('LECHE · Leche entera: contado 2');
    expect(sent).toEqual([
      { body: expect.objectContaining({ barcode: '7701234567890', quantity: '1', replace: false }) as unknown, key: true },
      { body: expect.objectContaining({ barcode: '7701234567890', quantity: '1', replace: false }) as unknown, key: true },
    ]);
    expect(code).toHaveValue('');
    const row = within(screen.getByRole('table', { name: 'Hoja de conteo' })).getByRole('row', { name: /LECHE/ });
    await waitFor(() => expect(within(row).getByText('-8')).toBeVisible());
  });

  it('muestra el error del código que no existe', async () => {
    mockApi(me, {
      ...context,
      'GET /inventory/counts/k-1': () => [200, count],
      'POST /inventory/counts/k-1/captures': () => problem(404, 'inventory.count.barcode_not_found'),
    });
    const user = userEvent.setup();
    renderApp('/inventory/counts/k-1');

    await user.type(await screen.findByLabelText('Código de barras'), '000{Enter}');

    expect(await screen.findByRole('alert')).toBeVisible();
  });
});

const transfer: Transfer = {
  id: 'x-1',
  companyId: 'c-1',
  originWarehouseId: 'w-a',
  transitWarehouseId: 'w-t',
  destinationWarehouseId: 'w-b',
  status: 'in_transit',
  dispatchDate: '2026-12-15',
  notes: null,
  closingAdjustmentId: null,
  lines: [
    {
      id: 'tl-1', lineNo: 1, productId: 'p-1', fromLocationId: null, toLocationId: null, lotNumber: null, quantity: '10', unit: 'unit',
      qtyBase: '10', dispatchValue: '1000', unitCost: '100', receivedQty: '0', shortageQty: '0', pending: '10',
    },
  ],
  receipts: [],
  rowVersion: 7,
};

describe('Transferencias', () => {
  it('recibe solo una parte de lo despachado', async () => {
    let received: unknown = null;
    mockApi(me, {
      ...context,
      'GET /inventory/transfers': () => [200, { items: [transfer], nextCursor: null }],
      'POST /inventory/transfers/x-1/receipts': ({ body }) => {
        received = body;
        return [200, { ...transfer, status: 'partially_received' }];
      },
    });
    const user = userEvent.setup();
    renderApp('/inventory/transfers');

    const row = await within(await screen.findByRole('table', { name: 'Transferencias' })).findByRole('row', { name: /A1/ });
    expect(within(row).getByText('En tránsito')).toBeVisible();
    await user.click(within(row).getByRole('button', { name: 'Recibir' }));
    const quantity = await screen.findByLabelText('Línea 1 (pendiente 10)');
    await user.clear(quantity);
    await user.type(quantity, '6');
    await user.click(screen.getByRole('button', { name: 'Guardar' }));

    await waitFor(() => expect(received).toEqual({ postingDate: null, rowVersion: 7, lines: [{ lineId: 'tl-1', quantity: '6' }] }));
  });

  const withWarehouses = (...warehouses: ReturnType<typeof warehouse>[]): Record<string, Handler> => ({
    ...context,
    'GET /organization/context': () => [
      200,
      {
        companies: [{ id: 'c-1', legalName: 'Empresa', baseCurrency: 'COP', isActive: true }],
        branches: [{ id: 'b-1', companyId: 'c-1', code: 'BOG', name: 'Bogotá', timeZone: 'America/Bogota', isActive: true }],
        warehouses,
      },
    ],
    'GET /inventory/transfers': () => [200, { items: [], nextCursor: null }],
  });

  it('avisa antes de despachar si la empresa no tiene almacén de tránsito', async () => {
    mockApi({ ...me, permissions: [...me.permissions, 'organization.structure.read'] }, withWarehouses(warehouse('w-a', 'A1'), warehouse('w-b', 'B1')));
    const user = userEvent.setup();
    renderApp('/inventory/transfers');

    await user.click(await screen.findByRole('button', { name: 'Nueva transferencia' }));
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
    await user.selectOptions(screen.getByLabelText('Origen'), 'w-a');

    const alert = screen.getByRole('alert');
    expect(alert).toHaveTextContent('Empresa no tiene un almacén de tránsito');
    expect(within(alert).getByRole('link', { name: 'Ir a Almacenes' })).toHaveAttribute('href', '/admin/warehouses');
  });

  it('pide elegir el tránsito cuando la empresa tiene varios y no lo ofrece como origen', async () => {
    mockApi(me, withWarehouses(warehouse('w-a', 'A1'), warehouse('w-b', 'B1'), warehouse('w-t', 'TR', 'transit'), warehouse('w-u', 'TR2', 'transit')));
    const user = userEvent.setup();
    renderApp('/inventory/transfers');

    await user.click(await screen.findByRole('button', { name: 'Nueva transferencia' }));
    const origin = screen.getByLabelText('Origen');
    expect(within(origin).queryByRole('option', { name: /TR/ })).not.toBeInTheDocument();
    await user.selectOptions(origin, 'w-a');

    const transit = screen.getByLabelText('Almacén de tránsito');
    expect(within(transit).getAllByRole('option').map((o) => o.textContent)).toEqual(['Elige el almacén de tránsito', 'TR — TR', 'TR2 — TR2']);
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
  });

  it('muestra por cuál tránsito pasa cuando hay uno solo', async () => {
    mockApi(me, withWarehouses(warehouse('w-a', 'A1'), warehouse('w-b', 'B1'), warehouse('w-t', 'TR', 'transit')));
    const user = userEvent.setup();
    renderApp('/inventory/transfers');

    await user.click(await screen.findByRole('button', { name: 'Nueva transferencia' }));
    await user.selectOptions(screen.getByLabelText('Origen'), 'w-a');

    expect(screen.getByText('Pasa por el almacén de tránsito TR — TR.')).toBeVisible();
    expect(screen.queryByLabelText('Almacén de tránsito')).not.toBeInTheDocument();
  });
});

describe('Cierre de periodo', () => {
  const closed: Period = {
    id: 'pe-1', companyId: 'c-1', startsOn: '2026-10-01', endsOn: '2026-10-31', status: 'closed', closedAt: '2026-11-02T13:00:00Z',
    closedBy: 'u-1', reopenedAt: null, reopenedBy: null, reopenReason: null, rowVersion: 3,
  };

  it('propone el mes siguiente al último cerrado y pide motivo para reabrir', async () => {
    const asked: unknown[] = [];
    mockApi(me, {
      ...context,
      'GET /inventory/periods': () => [200, [closed]],
      'POST /inventory/periods/close': ({ body }) => {
        asked.push(body);
        return [200, { ...closed, id: 'pe-2', startsOn: '2026-11-01', endsOn: '2026-11-30' }];
      },
      'POST /inventory/periods/reopen': ({ body }) => {
        asked.push(body);
        return [200, { ...closed, status: 'reopened' }];
      },
    });
    const user = userEvent.setup();
    renderApp('/inventory/periods');

    await user.click(await screen.findByRole('button', { name: 'Cerrar mes' }));
    expect(screen.getByLabelText('Mes')).toHaveValue('2026-11');
    await user.click(screen.getByRole('button', { name: 'Guardar' }));
    await waitFor(() => expect(asked).toEqual([{ companyId: 'c-1', month: '2026-11-01' }]));

    await user.click(await screen.findByRole('button', { name: 'Reabrir' }));
    const save = screen.getByRole('button', { name: 'Guardar' });
    expect(save).toBeDisabled();
    await user.type(screen.getByLabelText(/Motivo de reapertura/), 'Factura tardía');
    await user.click(save);
    await waitFor(() =>
      expect(asked.at(-1)).toEqual({ companyId: 'c-1', month: '2026-10-01', reason: 'Factura tardía', rowVersion: 3 }),
    );
  });
});

describe('Ajustes', () => {
  const adjustment: Adjustment = {
    id: 'a-1', companyId: 'c-1', warehouseId: 'w-a', reason: 'damage', notes: 'Se cayó la estiba', status: 'pending_approval',
    postingDate: '2026-12-15', sourceType: null, sourceId: null, requestedBy: 'u-1', reviewedBy: null, reviewedAt: null, rejectionReason: null,
    postedValue: null, rowVersion: 4,
    lines: [
      {
        id: 'al-1', lineNo: 1, productId: 'p-1', sku: null, productName: null, locationId: 'loc-1', locationCode: null, lotNumber: 'L-001',
        expiresOn: null, quantity: '-2', unit: 'unit', unitCost: null, value: null,
      },
    ],
  };
  const twoBranches: Record<string, Handler> = {
    ...context,
    'GET /organization/context': () => [
      200,
      {
        companies: [{ id: 'c-1', legalName: 'Empresa', baseCurrency: 'COP', isActive: true }],
        branches: [
          { id: 'b-1', companyId: 'c-1', code: 'BOG', name: 'Bogotá', timeZone: 'America/Bogota', isActive: true },
          { id: 'b-2', companyId: 'c-1', code: 'CAL', name: 'Cali', timeZone: 'America/Bogota', isActive: true },
        ],
        warehouses: [warehouse('w-a', 'A1'), { ...warehouse('w-c', 'C1'), branchId: 'b-2' }],
      },
    ],
  };

  it('lista solo los de la sucursal elegida, también al cambiarla', async () => {
    const calls = mockApi(me, {
      ...twoBranches,
      'GET /inventory/adjustments': ({ url }) => [
        200,
        {
          items: [url.searchParams.get('branchId') === 'b-2' ? { ...adjustment, id: 'a-2', warehouseId: 'w-c' } : adjustment],
          nextCursor: null,
        },
      ],
    });
    const user = userEvent.setup();
    renderApp('/inventory/adjustments');

    const table = () => within(screen.getByRole('table', { name: 'Ajustes de inventario' }));
    expect(await screen.findByRole('cell', { name: 'A1' })).toBeVisible();

    await user.click(screen.getByRole('button', { name: /empresa y sucursal/i }));
    await user.click(screen.getByRole('menuitemradio', { name: 'Cali' }));

    expect(await screen.findByRole('cell', { name: 'C1' })).toBeVisible();
    expect(table().queryByRole('cell', { name: 'A1' })).not.toBeInTheDocument();
    const listed = calls.filter((c) => c.startsWith('GET /inventory/adjustments')).map((c) => new URL(c.slice(4), 'http://x').searchParams.get('branchId'));
    expect(listed).toEqual(['b-1', 'b-2']);
    setOrgSelection({ companyId: 'c-1', branchId: 'b-1' });
  });

  it('un ajuste nuevo solo ofrece los almacenes de la sucursal elegida', async () => {
    mockApi(me, { ...twoBranches, 'GET /inventory/adjustments': () => [200, { items: [], nextCursor: null }], 'GET /catalog/products': () => [200, { items: [], nextCursor: null }] });
    const user = userEvent.setup();
    renderApp('/inventory/adjustments');
    const offered = () => within(screen.getByLabelText('Almacén')).getAllByRole('option').slice(1).map((o) => o.textContent);

    await user.click(await screen.findByRole('button', { name: 'Nuevo ajuste' }));
    expect(offered()).toEqual(['A1 · A1']);
    await user.click(screen.getByRole('button', { name: 'Cancelar' }));

    await user.click(screen.getByRole('button', { name: /empresa y sucursal/i }));
    await user.click(screen.getByRole('menuitemradio', { name: 'Cali' }));
    await user.click(await screen.findByRole('button', { name: 'Nuevo ajuste' }));
    expect(offered()).toEqual(['C1 · C1']);
    setOrgSelection({ companyId: 'c-1', branchId: 'b-1' });
  });

  it('con una empresa sin sucursales no muestra los ajustes de las demás', async () => {
    const calls = mockApi(me, {
      ...context,
      'GET /organization/context': () => [
        200,
        { companies: [{ id: 'c-9', legalName: 'Sin sedes', baseCurrency: 'COP', isActive: true }], branches: [], warehouses: [] },
      ],
    });
    renderApp('/inventory/adjustments');

    expect(await screen.findByText(/no tiene sucursales activas/)).toBeVisible();
    expect(screen.queryByRole('table')).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Nuevo ajuste' })).not.toBeInTheDocument();
    expect(calls.filter((c) => c.startsWith('GET /inventory/adjustments'))).toEqual([]);
  });

  it('muestra un ajuste con sus productos sin poder cambiarlo', async () => {
    mockApi({ ...me, permissions: [...me.permissions, 'catalog.products.read'] }, {
      ...context,
      'GET /inventory/adjustments': () => [200, { items: [adjustment], nextCursor: null }],
      'GET /inventory/adjustments/a-1': () => [
        200,
        { ...adjustment, lines: [{ ...adjustment.lines[0], sku: 'LECHE', productName: 'Leche entera', locationCode: 'N-01' }] },
      ],
    });
    const user = userEvent.setup();
    renderApp('/inventory/adjustments');

    await user.click(await screen.findByRole('button', { name: /^Ver el ajuste del .* por Avería$/ }));

    const dialog = within(await screen.findByRole('dialog', { name: 'Ajuste de inventario' }));
    const line = await dialog.findByRole('row', { name: /LECHE · Leche entera/ });
    expect(line).toHaveTextContent('Ubicación: N-01 · Lote: L-001');
    await waitFor(() => expect(line).toHaveTextContent('-2 Unidad'));
    expect(dialog.getByText('A1 · A1')).toBeVisible();
    expect(dialog.getByText('Se cayó la estiba')).toBeVisible();
    expect(dialog.queryByRole('button', { name: 'Aprobar' })).not.toBeInTheDocument();
  });

  const product = (id: string, sku: string, tracksLots: boolean, tracksExpiry = false) => ({
    id, parentId: null, sku, name: sku, categoryId: null, type: 'stockable', baseUnit: 'unit', tracksLots, tracksSerials: false, tracksExpiry,
    isWeighable: false, costingMethod: 'average', taxCategory: null, isActive: true, attributes: [], rowVersion: 1,
  });

  it('pide el lote del producto que lo maneja y el vencimiento solo en una entrada', async () => {
    const sent: unknown[] = [];
    mockApi(me, {
      ...context,
      'GET /inventory/adjustments': () => [200, { items: [], nextCursor: null }],
      'GET /catalog/products': () => [200, { items: [product('p-1', 'TORNILLO', false), product('p-2', 'YOGUR', true, true)], nextCursor: null }],
      'POST /inventory/adjustments': ({ body }) => {
        sent.push(body);
        return [201, { id: 'a-1', status: 'posted' }];
      },
    });
    const user = userEvent.setup();
    renderApp('/inventory/adjustments');

    await user.click(await screen.findByRole('button', { name: 'Nuevo ajuste' }));
    const dialog = within(screen.getByRole('dialog'));
    await user.selectOptions(dialog.getByLabelText('Almacén'), 'A1 · A1');
    const product1 = dialog.getByLabelText('Producto (línea 1)');
    await waitFor(() => expect(within(product1).getByRole('option', { name: 'TORNILLO · TORNILLO' })).toBeInTheDocument());

    // Sin lotes no hay nada que pedir.
    await user.selectOptions(product1, 'TORNILLO · TORNILLO');
    expect(dialog.queryByLabelText(/Lote/)).not.toBeInTheDocument();

    await user.selectOptions(product1, 'YOGUR · YOGUR');
    await user.type(dialog.getByLabelText(/^Cantidad/), '-2');
    expect(dialog.getByLabelText(/Lote/)).toBeRequired();
    expect(dialog.queryByLabelText('Vencimiento')).not.toBeInTheDocument();
    expect(dialog.getByRole('button', { name: 'Guardar' })).toBeDisabled();

    await user.clear(dialog.getByLabelText(/^Cantidad/));
    await user.type(dialog.getByLabelText(/^Cantidad/), '5');
    await user.type(dialog.getByLabelText(/Lote/), ' L-001 ');
    await user.type(dialog.getByLabelText('Vencimiento'), '2027-03-31');
    await user.click(dialog.getByRole('button', { name: 'Guardar' }));

    await waitFor(() =>
      expect(sent[0]).toMatchObject({ lines: [{ productId: 'p-2', lotNumber: 'L-001', expiresOn: '2027-03-31', quantity: '5' }] }),
    );
  });
});
