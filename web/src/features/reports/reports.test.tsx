import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { permissions, type Dashboard } from './api';
import { permissions as partiesPermissions } from '@/features/parties/api';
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
  permissions: [...Object.values(permissions), partiesPermissions.read],
  modules: ['reports', 'parties'],
  features: [],
  flags: [],
};

const branch = (id: string, companyId: string, code: string) => ({ id, companyId, code, name: `Sucursal ${code}`, timeZone: 'America/Bogota', isActive: true });
const warehouse = (id: string, branchId: string, code: string) => ({ id, branchId, code, name: `Almacén ${code}`, isActive: true });
const routes = (extra: Record<string, Handler> = {}): Record<string, Handler> => ({
  ...emptyCatalog,
  'GET /organization/context': () => [
    200,
    {
      companies: [{ id: 'c-1', legalName: 'Empresa', baseCurrency: 'COP', isActive: true }],
      branches: [branch('b-1', 'c-1', 'BOG'), branch('b-2', 'c-1', 'MED')],
      warehouses: [warehouse('w-1', 'b-1', 'PPAL'), warehouse('w-2', 'b-2', 'NORTE')],
    },
  ],
  'GET /parties': () => [200, { items: [{ id: 'p-1', displayName: 'Tienda La 10', idNumber: '900123' }], nextCursor: null }],
  ...extra,
});

const report = (items: object[], extra: object = {}) => ({
  currency: 'COP', from: '2026-12-01', to: '2026-12-25', dataAsOf: null, building: false, items, totals: null, nextCursor: null, ...extra,
});
const day = (period: string, total: string) => ({
  period, id: null, code: null, name: null, unit: null, documents: 3, quantity: null, discount: null, net: '100.0000', tax: '10.0000', total,
});
const totals = { rows: 2, documents: 6, net: '200.0000', tax: '20.0000', total: '1234567.0000' };

const sentTo = (calls: string[], route: string) => calls.filter((c) => c.startsWith(`GET /reports/${route}?`)).map((c) => new URLSearchParams(c.split('?')[1]));

describe('Reporte de ventas', () => {
  it('abre por día con lo que va del mes de toda la empresa, y muestra los totales y el importe en su moneda', async () => {
    const calls = mockApi(me, routes({ 'GET /reports/sales': () => [200, report([day('2026-12-24', '110.0000')], { totals })] }));
    renderApp('/reports/sales');

    expect(await screen.findByRole('row', { name: /24.*110/ })).toBeVisible();
    expect(screen.getByRole('table', { name: 'Ventas' })).toBeVisible();
    expect(screen.getByText(/1\.234\.567/)).toBeVisible();
    const [query] = sentTo(calls, 'sales');
    expect(query!.get('companyId')).toBe('c-1');
    expect(query!.get('from')).toMatch(/-01$/);
    expect(query!.has('branchId')).toBe(false);
    expect(screen.queryByText(/Datos al/)).toBeNull();
  });

  it('avisa hasta cuándo llegan los datos si van retrasados', async () => {
    mockApi(me, routes({ 'GET /reports/sales': () => [200, report([], { dataAsOf: '2026-12-25T15:04:00Z' })] }));
    renderApp('/reports/sales');
    expect(await screen.findByText(/Datos al .*10:04/)).toBeVisible();
  });

  it('avisa que las cifras están incompletas mientras se resume el histórico', async () => {
    mockApi(me, routes({ 'GET /reports/sales': () => [200, report([], { building: true })] }));
    renderApp('/reports/sales');
    expect(await screen.findByText(/Aún se está resumiendo el histórico/)).toBeVisible();
  });

  it('conserva los totales al pasar de página: solo llegan con la primera', async () => {
    mockApi(
      me,
      routes({
        'GET /reports/sales': ({ url }) =>
          url.searchParams.has('Cursor')
            ? [200, report([day('2026-12-02', '20.0000')])]
            : [200, report([day('2026-12-24', '110.0000')], { totals, nextCursor: 'sigue' })],
      }),
    );
    renderApp('/reports/sales');
    await screen.findByText(/1\.234\.567/);
    await userEvent.click(screen.getByRole('button', { name: 'Siguiente' }));
    expect(await screen.findByRole('row', { name: /2 dic|02/ })).toBeVisible();
    expect(screen.getByText(/1\.234\.567/)).toBeVisible();
  });

  it('por producto quita el filtro de cliente, que ese reporte no admite, y lo recupera al volver', async () => {
    const calls = mockApi(me, routes({ 'GET /reports/sales': () => [200, report([])] }));
    renderApp('/reports/sales');
    const user = userEvent.setup();
    const customer = await screen.findByRole('combobox', { name: 'Cliente' });
    await user.click(customer);
    await user.click(await screen.findByRole('option', { name: /Tienda La 10/ }));
    await waitFor(() => expect(sentTo(calls, 'sales').at(-1)!.get('customerId')).toBe('p-1'));

    await user.selectOptions(screen.getByLabelText('Agrupar por'), 'product');
    await waitFor(() => expect(sentTo(calls, 'sales').at(-1)!.get('groupBy')).toBe('product'));
    expect(sentTo(calls, 'sales').at(-1)!.has('customerId')).toBe(false);
    expect(screen.queryByRole('combobox', { name: 'Cliente' })).toBeNull();
  });

  it('no ofrece elegir terceros a quien no puede consultarlos', async () => {
    mockApi({ ...me, permissions: [permissions.salesRead] }, routes({ 'GET /reports/sales': () => [200, report([])] }));
    renderApp('/reports/sales');
    expect(await screen.findByLabelText('Agrupar por')).toBeVisible();
    expect(screen.queryByRole('combobox', { name: 'Cliente' })).toBeNull();
  });

  it('exporta en el servidor con los mismos filtros de la pantalla', async () => {
    let sent: unknown;
    mockApi(
      me,
      routes({
        'GET /reports/sales': () => [200, report([])],
        'POST /exports': ({ body }) => {
          sent = body;
          return [202, { id: 'j-1' }];
        },
      }),
    );
    renderApp('/reports/sales');
    await userEvent.selectOptions(await screen.findByLabelText('Sucursal', { selector: 'main select' }), await screen.findByRole('option', { name: /MED/ }));
    await userEvent.click(await screen.findByRole('button', { name: /Excel/ }));
    await waitFor(() => expect(sent).toMatchObject({ list: 'reports.sales', format: 'xlsx', parameters: { companyId: 'c-1', branchId: 'b-2' } }));
  });

  it('sin el permiso no se abre', async () => {
    const calls = mockApi({ ...me, permissions: [permissions.fiscalRead] }, routes());
    renderApp('/reports/sales');
    expect(await screen.findByText(/No tienes acceso a esta pantalla/)).toBeVisible();
    expect(sentTo(calls, 'sales')).toHaveLength(0);
  });
});

describe('Reporte de comisiones', () => {
  const luis = { salespersonId: 'p-1', identification: '800200', name: 'Luis Rojas', sales: '2000.0000', earned: '300.0000', subtracted: '100.0000', net: '200.0000' };
  const movement = {
    id: 'm-1', day: '2026-12-20', salespersonId: 'p-1', salespersonName: 'Luis Rojas', documentId: 'd-1', documentType: 'sales.invoice', number: 'FV-9',
    customerName: 'Tienda La 10', isReversal: true, sales: '-1000.0000', percent: '7.500000', amount: '-75.0000',
  };

  it('del vendedor pasa a sus documentos, y exporta lo que se está viendo', async () => {
    let sent: unknown;
    const calls = mockApi(
      me,
      routes({
        'GET /reports/commissions': () => [200, report([luis], { totals: { salespeople: 1, sales: '2000.0000', earned: '300.0000', subtracted: '100.0000', net: '200.0000' } })],
        'GET /reports/commission-movements': () => [200, report([movement], { totals: { movements: 4, sales: '-1000.0000', amount: '-75.0000' } })],
        'GET /parties/p-1': () => [200, { party: { id: 'p-1', displayName: 'Luis Rojas', idNumber: '800200' } }],
        'POST /exports': ({ body }) => {
          sent = body;
          return [202, { id: 'j-1' }];
        },
      }),
    );
    renderApp('/reports/commissions');
    const user = userEvent.setup();
    expect(await screen.findByRole('row', { name: /800200.*2\.000.*300.*100.*200/ })).toBeVisible();
    await user.click(screen.getByRole('button', { name: 'Ver el detalle de Luis Rojas' }));

    expect(await screen.findByRole('row', { name: /Anulación: Factura.*FV-9.*Tienda La 10.*7,5 %/ })).toBeVisible();
    expect(sentTo(calls, 'commission-movements').at(-1)!.get('salespersonId')).toBe('p-1');
    await user.click(await screen.findByRole('button', { name: /Excel/ }));
    await waitFor(() => expect(sent).toMatchObject({ list: 'reports.commission_movements', parameters: { companyId: 'c-1', salespersonId: 'p-1' } }));
  });

  it('ver las ventas no deja ver las comisiones', async () => {
    const calls = mockApi({ ...me, permissions: [permissions.salesRead] }, routes());
    renderApp('/reports/commissions');
    expect(await screen.findByText(/No tienes acceso a esta pantalla/)).toBeVisible();
    expect(calls.some((c) => c.includes('commission'))).toBe(false);
  });
});

describe('Los demás reportes', () => {
  const aging = { partyId: 'p-1', identification: '900123', name: 'Tienda La 10', current: '1.0000', days1To30: '2.0000', days31To60: '3.0000', days61To90: '4.0000', over90: '5.0000', credits: '-6.0000', balance: '9.0000' };
  it.each([
    ['receivables-aging', 'Cartera por edades', aging, /Tienda La 10/],
    ['payables-aging', 'Cuentas por pagar', aging, /Tienda La 10/],
    ['stock-valuation', 'Existencias valorizadas', { id: 'x', code: 'CAFE', name: 'Café', unit: 'unit', quantity: '10.000000', unitCost: '2.5', value: '25.0000' }, /CAFE.*10.*25/],
    ['stock-movements', 'Movimientos por tipo', { kind: 'sale', productId: null, sku: null, name: null, unit: null, movements: 7, quantityIn: null, quantityOut: null, valueIn: '0.0000', valueOut: '70.0000' }, /Venta.*7/],
    ['turnover', 'Rotación', { productId: 'x', sku: 'CAFE', name: 'Café', unit: 'unit', sold: '8.000000', cost: '20.0000', averageQuantity: '4.000000', averageValue: '10.0000', turnover: '2.0000', daysOfStock: '12.5' }, /CAFE.*12,5/],
    ['replenishment', 'Reposición', { productId: 'x', sku: 'CAFE', name: 'Café', unit: 'unit', warehouseId: 'w-1', warehouseCode: 'PPAL', warehouseName: 'Principal', minQuantity: '10.000000', maxQuantity: '30.000000', onHand: '4.000000', reserved: '1.000000', available: '3.000000', inTransit: '0.000000', onOrder: '2.000000', suggested: '25.000000' }, /PPAL · Principal.*25/],
    ['fiscal-documents', 'Documentos fiscales', { documentType: 'invoice', status: 'accepted', documents: 12, inContingency: 1 }, /12/],
  ])('%s muestra sus filas', async (id, title, row, expected) => {
    mockApi(me, routes({ [`GET /reports/${id}`]: () => [200, report([row])] }));
    renderApp(`/reports/${id}`);
    expect(await screen.findByRole('row', { name: expected })).toBeVisible();
    expect(screen.getByRole('table', { name: title })).toBeVisible();
  });

  it('al cambiar de sucursal solo ofrece sus almacenes y olvida el elegido', async () => {
    const calls = mockApi(me, routes({ 'GET /reports/stock-valuation': () => [200, report([])] }));
    renderApp('/reports/stock-valuation');
    const user = userEvent.setup();
    await user.selectOptions(await screen.findByLabelText('Almacén'), await screen.findByRole('option', { name: /PPAL/ }));
    await waitFor(() => expect(sentTo(calls, 'stock-valuation').at(-1)!.get('warehouseId')).toBe('w-1'));
    await user.selectOptions(screen.getByLabelText('Sucursal', { selector: 'main select' }), 'b-2');
    await waitFor(() => expect(sentTo(calls, 'stock-valuation').at(-1)!.get('branchId')).toBe('b-2'));
    expect(sentTo(calls, 'stock-valuation').at(-1)!.has('warehouseId')).toBe(false);
    expect(within(screen.getByLabelText('Almacén')).queryByText(/PPAL/)).toBeNull();
  });
});

describe('Tablero', () => {
  const dashboard: Dashboard = {
    currency: 'COP', today: '2026-12-25', dataAsOf: null, building: false,
    salesToday: { total: '150.0000', documents: 2, previous: '100.0000' },
    salesMonth: { total: '900.0000', documents: 1, previous: '0.0000' },
    receivable: { pending: '5000.0000', overdue: '1200.0000' },
    payable: { pending: '700.0000', overdue: '0.0000' },
    stock: { value: '88000.0000', products: 14 },
    belowMinimum: 3,
  };

  it('muestra los seis indicadores con su comparación y el enlace a su reporte', async () => {
    mockApi(me, routes({ 'GET /reports/dashboard': () => [200, dashboard] }));
    renderApp('/');
    const board = await screen.findByRole('region', { name: 'Cómo va la empresa' });
    expect(await within(board).findAllByRole('listitem')).toHaveLength(6);
    expect(within(board).getByText(/\+50.*frente a ayer/)).toBeVisible();
    // Sin ventas el mes anterior no se inventa un porcentaje.
    expect(within(board).getByText(/sin ventas .* para comparar/)).toBeVisible();
    expect(within(board).getByText(/1\.200.*vencido/)).toBeVisible();
    expect(within(board).getByRole('link', { name: 'Productos bajo el mínimo' })).toHaveAttribute('href', '/reports/replenishment');
  });

  it('omite los indicadores que el usuario no puede ver', async () => {
    mockApi(me, routes({ 'GET /reports/dashboard': () => [200, { ...dashboard, receivable: null, payable: null, stock: null, belowMinimum: null }] }));
    renderApp('/');
    const board = await screen.findByRole('region', { name: 'Cómo va la empresa' });
    expect(await within(board).findAllByRole('listitem')).toHaveLength(2);
    expect(within(board).queryByText('Por cobrar')).toBeNull();
  });

  it('sin permiso para el tablero, el inicio no lo pide', async () => {
    const calls = mockApi({ ...me, permissions: [] }, routes());
    renderApp('/');
    expect(await screen.findByTestId('tenant-id')).toBeVisible();
    expect(calls.some((c) => c.includes('/reports/'))).toBe(false);
  });
});
