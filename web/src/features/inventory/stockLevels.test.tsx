import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { permissions, type StockLevel } from './api';
import { catalogProductsRead } from '@/shared/auth/access';
import type { CurrentIdentity } from '@/shared/auth/me';
import { emptyCatalog, mockApi, problem, renderApp, type Handler } from '@/test/app';

const me: CurrentIdentity = {
  userId: 'sub-1',
  tenantId: 't-1',
  username: 'ana@example.com',
  email: 'ana@example.com',
  displayName: 'Ana Pérez',
  language: 'es-CO',
  timeZone: 'America/Bogota',
  permissions: [permissions.stockRead, permissions.stockLevelManage, catalogProductsRead],
  modules: ['inventory', 'catalog'],
  features: [],
  flags: [],
};
const level: StockLevel = {
  id: 'n-1', productId: 'p-1', sku: 'CAFE', productName: 'Café molido', unit: 'unit', warehouseId: 'w-1', warehouseCode: 'PPAL', warehouseName: 'Principal',
  minQuantity: '10.000000', maxQuantity: null, rowVersion: 7,
};
const routes = (extra: Record<string, Handler> = {}): Record<string, Handler> => ({
  ...emptyCatalog,
  'GET /catalog/products': () => [200, { items: [{ id: 'p-1', sku: 'CAFE', name: 'Café molido', baseUnit: 'unit' }], nextCursor: null }],
  'GET /organization/context': () => [
    200,
    {
      companies: [{ id: 'c-1', legalName: 'Empresa', isActive: true }],
      branches: [{ id: 'b-1', companyId: 'c-1', code: 'BOG', name: 'Bogotá', timeZone: 'America/Bogota', isActive: true }],
      warehouses: [{ id: 'w-1', branchId: 'b-1', code: 'PPAL', name: 'Principal', isActive: true }],
    },
  ],
  'GET /inventory/stock-levels': () => [200, { items: [level], nextCursor: null }],
  ...extra,
});

describe('Mínimos y máximos', () => {
  it('cambia el máximo con la versión que se leyó', async () => {
    let sent: unknown;
    mockApi(me, routes({ 'PUT /inventory/stock-levels': ({ body, key }) => { sent = { body, key }; return [200, level]; } }));
    renderApp('/inventory/stock-levels');
    const user = userEvent.setup();
    await user.click(await screen.findByRole('button', { name: 'Cambiar Café molido en Principal' }));
    const dialog = await screen.findByRole('dialog');
    await user.type(within(dialog).getByLabelText('Máximo'), '40');
    await user.click(within(dialog).getByRole('button', { name: 'Guardar' }));
    await waitFor(() => expect(sent).toMatchObject({ body: { productId: 'p-1', warehouseId: 'w-1', maxQuantity: '40', rowVersion: 7 } }));
    expect((sent as { key: string }).key).toBeTruthy();
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
  });

  it('muestra en el formulario por qué el servidor lo rechaza', async () => {
    mockApi(me, routes({ 'PUT /inventory/stock-levels': () => problem(422, 'inventory.stock_level.invalid') }));
    renderApp('/inventory/stock-levels');
    const user = userEvent.setup();
    await user.click(await screen.findByRole('button', { name: 'Cambiar Café molido en Principal' }));
    const dialog = await screen.findByRole('dialog');
    await user.type(within(dialog).getByLabelText('Máximo'), '1');
    await user.click(within(dialog).getByRole('button', { name: 'Guardar' }));
    expect(await within(dialog).findByText(/el máximo debe ser mayor o igual que el mínimo/)).toBeVisible();
  });

  it('elimina solo después de confirmar', async () => {
    const calls = mockApi(me, routes({ 'DELETE /inventory/stock-levels/n-1': () => [204] }));
    renderApp('/inventory/stock-levels');
    const user = userEvent.setup();
    await user.click(await screen.findByRole('button', { name: /^Eliminar/ }));
    const dialog = await screen.findByRole('dialog');
    expect(calls.some((c) => c.startsWith('DELETE'))).toBe(false);
    await user.click(within(dialog).getByRole('button', { name: 'Eliminar' }));
    await waitFor(() => expect(calls.some((c) => c.startsWith('DELETE /inventory/stock-levels/n-1'))).toBe(true));
  });

  it('quien solo consulta existencias los ve sin poder cambiarlos', async () => {
    mockApi({ ...me, permissions: [permissions.stockRead] }, routes());
    renderApp('/inventory/stock-levels');
    expect(await screen.findByRole('row', { name: /CAFE/ })).toBeVisible();
    expect(screen.queryByRole('button', { name: 'Nuevo mínimo' })).toBeNull();
    expect(screen.queryByRole('button', { name: /Café molido/ })).toBeNull();
  });
});
