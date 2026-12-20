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

const pendingOrders: Handler = ({ url }) => [200, { items: url.searchParams.get('branchId') === 'b-1' ? [order] : [], nextCursor: null }];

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
