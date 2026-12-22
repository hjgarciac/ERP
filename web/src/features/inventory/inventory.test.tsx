import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { permissions, type StockRow } from './api';
import { catalogProductsRead } from '@/shared/auth/access';
import type { CurrentIdentity } from '@/shared/auth/me';
import { emptyCatalog, mockApi, renderApp, type Handler } from '@/test/app';

const me: CurrentIdentity = {
  userId: 'sub-1',
  tenantId: 't-1',
  username: 'ana@example.com',
  email: 'ana@example.com',
  displayName: 'Ana Pérez',
  language: 'es-CO',
  timeZone: 'America/Bogota',
  permissions: [permissions.stockRead, catalogProductsRead],
  modules: ['inventory', 'catalog'],
  features: [],
  flags: [],
};

const milk: StockRow = {
  id: 's-1',
  productId: 'p-1',
  sku: 'LECHE',
  productName: 'Leche entera',
  unit: 'unit',
  warehouseId: 'w-1',
  warehouseCode: 'FRIO',
  warehouseName: 'Cuarto frío',
  branchCode: 'BOG',
  locationId: 'l-1',
  locationCode: 'N-01',
  locationName: 'Nevera 1',
  lotNumber: 'L-000',
  expiresOn: '2026-01-31',
  isExpired: true,
  onHand: '1250.500000',
  reserved: '50.000000',
  available: '1200.500000',
  inTransit: '0.000000',
};
const coffee: StockRow = {
  ...milk,
  id: 's-2',
  productId: 'p-2',
  sku: 'CAFE',
  productName: 'Café molido',
  warehouseId: 'w-2',
  warehouseCode: 'PPAL',
  warehouseName: 'Principal',
  locationId: null,
  locationCode: null,
  locationName: null,
  lotNumber: null,
  expiresOn: null,
  isExpired: false,
  onHand: '-3.000000',
  reserved: '0.000000',
  available: '-3.000000',
};

const branch = { id: 'b-1', companyId: 'c-1', code: 'BOG', name: 'Bogotá', timeZone: 'America/Bogota', isActive: true };
const warehouse = (id: string, code: string, name: string) => ({ id, branchId: 'b-1', code, name, isActive: true });
const routes = (extra: Record<string, Handler> = {}): Record<string, Handler> => ({
  ...emptyCatalog,
  'GET /catalog/uoms': () => [200, { items: [{ code: 'unit', name: 'Unidad' }], categories: [] }],
  'GET /catalog/products': () => [200, { items: [{ id: 'p-1', sku: 'LECHE', name: 'Leche entera' }], nextCursor: null }],
  'GET /organization/context': () => [
    200,
    {
      companies: [{ id: 'c-1', legalName: 'Empresa', isActive: true }],
      branches: [branch],
      warehouses: [warehouse('w-1', 'FRIO', 'Cuarto frío'), warehouse('w-2', 'PPAL', 'Principal')],
    },
  ],
  'GET /inventory/stock': () => [200, { items: [milk, coffee], nextCursor: null }],
  ...extra,
});

describe('Existencias', () => {
  it('muestra los saldos por almacén, ubicación y lote, y señala el lote vencido', async () => {
    mockApi(me, routes());
    renderApp('/inventory/stock');

    const table = await screen.findByRole('table', { name: 'Existencias' });
    const cold = await within(table).findByRole('row', { name: /LECHE/ });
    for (const text of ['FRIO · Cuarto frío', 'N-01 · Nevera 1', 'L-000', 'Vencido', '1.250,5', '50', '1.200,5']) {
      expect(within(cold).getByText(text)).toBeVisible();
    }
    await waitFor(() => expect(within(cold).getByText('Unidad')).toBeVisible());
    const main = within(table).getByRole('row', { name: /CAFE/ });
    expect(within(main).getByText('Sin ubicación')).toBeVisible();
    expect(within(main).getAllByText('-3')).toHaveLength(2);
    expect(within(main).queryByText('Vencido')).toBeNull();
  });

  it('filtra por producto y almacén en la Api', async () => {
    const asked: string[] = [];
    mockApi(
      me,
      routes({
        'GET /inventory/stock': ({ url }) => {
          asked.push(`${url.searchParams.get('productId')} ${url.searchParams.get('warehouseId')}`);
          return [200, { items: [milk], nextCursor: null }];
        },
      }),
    );
    const user = userEvent.setup();
    renderApp('/inventory/stock');

    await user.selectOptions(await screen.findByLabelText('Almacén'), await screen.findByRole('option', { name: 'FRIO · Cuarto frío' }));
    await user.selectOptions(screen.getByLabelText('Producto'), await screen.findByRole('option', { name: 'LECHE · Leche entera' }));

    await waitFor(() => expect(asked.at(-1)).toBe('p-1 w-1'));
    expect(asked[0]).toBe('null null');
  });

  it('sin permiso para consultar productos no los pide ni los enlaza', async () => {
    const calls = mockApi({ ...me, permissions: [permissions.stockRead] }, routes());
    renderApp('/inventory/stock');

    expect(await screen.findByText('Leche entera')).toBeVisible();
    expect(screen.queryByRole('link', { name: 'Leche entera' })).toBeNull();
    expect(screen.queryByLabelText('Producto')).toBeNull();
    expect(calls.some((c) => c.includes('/catalog/'))).toBe(false);
  });
});
