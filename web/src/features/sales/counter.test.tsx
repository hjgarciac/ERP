import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { permissions, type SalesDocument, type SalesDraft } from './api';
import type { CurrentIdentity } from '@/shared/auth/me';
import { mockApi, problem, renderApp, type Handler } from '@/test/app';
import { toastStore } from '@/shared/ui/toast-store';

const cashier: CurrentIdentity = {
  userId: 'sub-1', tenantId: 't-1', username: 'caja@example.com', email: 'caja@example.com', displayName: 'Caja Uno', language: 'es-CO',
  timeZone: 'America/Bogota', modules: ['sales', 'receivables'], features: [], flags: [],
  permissions: [permissions.posTicketRead, permissions.posTicketCreate, 'receivables.receipt.create', 'receivables.cash_session.operate', 'currencies.rates.read'],
};
const without = (...removed: string[]): CurrentIdentity => ({ ...cashier, permissions: cashier.permissions.filter((p) => !removed.includes(p)) });

const party = { id: 'pa-1', companyId: null, kind: 'organization', idType: 'tax_id', idNumber: '900100', idCheckDigit: null, displayName: 'Tienda Uno', tradeName: null, isActive: true, roles: ['customer'] };

/** Lo que devolvería la Api: 3.300 por unidad, sin impuestos. */
function sale(body: SalesDraft, over: object = {}): SalesDocument {
  const total = String(body.lines.reduce((sum, l) => sum + 3300 * Number(l.quantity), 0));
  return {
    header: {
      id: 'd-1', type: 'sales.pos_ticket', status: 'draft', companyId: 'c-1', branchId: 'b-1', partyId: 'pa-1', number: null, currency: 'COP',
      referenceCurrency: null, referenceRate: null, referenceTotal: null, subtotal: total, discountTotal: '0', taxTotal: '0', withholdingTotal: '0',
      total, payableTotal: total, rowVersion: 1, ...over,
    },
    lines: body.lines.map((l, i) => ({ id: `l-${i}`, productId: l.productId, description: 'Leche entera', quantity: l.quantity, unit: 'unit', unitPrice: '3300', total })),
    paymentKind: 'cash', installments: [], approvals: [], taxes: [], pending: null,
  } as unknown as SalesDocument;
}

function setup(over: Record<string, Handler> = {}, identity = cashier) {
  const issued: Record<string, unknown>[] = [];
  const issue: Handler = ({ body }) => {
    issued.push(body as Record<string, unknown>);
    const paid = (body as SalesDraft).payments;
    return [201, { ...sale(body as SalesDraft, { status: 'issued', number: `TIQ-${issued.length}` }), receipt: paid ? { id: 'r-1', number: 'RC-7' } : null }];
  };
  const calls = mockApi(identity, {
    'GET /organization/context': () => [200, {
      companies: [{ id: 'c-1', legalName: 'Empresa', baseCurrency: 'COP', isActive: true }],
      branches: [{ id: 'b-1', companyId: 'c-1', code: 'BOG', name: 'Bogotá', timeZone: 'America/Bogota', isActive: true }],
      warehouses: [{ id: 'w-a', branchId: 'b-1', code: 'A1', name: 'Principal', type: 'normal', isActive: true }],
    }],
    'GET /parties': () => [200, { items: [party], nextCursor: null }],
    'GET /parties/pa-1': () => [200, { party, roles: [], contacts: [], addresses: [] }],
    'GET /currencies/rate-types': () => [200, { items: [], providers: [], currencies: ['COP', 'USD'] }],
    'GET /receivables/cash-sessions/current': () => [200, { session: { id: 's-1', branchId: 'b-1' } }],
    'GET /sales/products/lookup': () => [200, [{
      productId: 'p-1', sku: 'LECHE', name: 'Leche entera', type: 'stockable', unit: 'unit', baseUnit: 'unit', unitPrice: '3300', priceCurrency: 'COP',
      priceIncludesTax: false, available: '50', byBarcode: true,
    }]],
    'POST /sales/pos-tickets/calculate': ({ body }) => [200, sale(body as SalesDraft)],
    'POST /sales/invoices/calculate': ({ body }) => [200, sale(body as SalesDraft)],
    'POST /sales/pos-tickets': issue,
    'POST /sales/invoices': issue,
    ...over,
  });
  return { issued, calls, user: userEvent.setup() };
}

async function scan(user: ReturnType<typeof userEvent.setup>, choose = true) {
  if (choose) {
    await screen.findByRole('option', { name: 'Tienda Uno · 900100' });
    await user.selectOptions(screen.getByLabelText('Cliente'), 'pa-1');
  }
  await user.type(screen.getByRole('combobox', { name: /código de barras/i }), '7701{Enter}');
  await screen.findByLabelText('Cantidad de LECHE · Leche entera');
}

const collectButton = () => screen.getByRole('button', { name: /Emitir y cobrar/ });
const totals = () => screen.getByRole('complementary', { name: 'Totales' });

describe('Venta de mostrador', () => {
  it('se cobra con el teclado: recibe un billete, muestra el vuelto y queda lista para el siguiente', async () => {
    const { issued, user } = setup();
    renderApp('/sales/pos');
    await scan(user);
    expect(screen.queryByLabelText('Forma de pago')).not.toBeInTheDocument();
    await waitFor(() => expect(collectButton()).toBeEnabled());

    await user.keyboard('{F4}');
    expect(screen.getByLabelText('Recibido')).toHaveFocus();
    await user.keyboard('3000');
    expect(await screen.findByText(/Faltan.*300/)).toBeVisible();
    expect(collectButton()).toBeDisabled();
    await user.keyboard('{Control>}{Enter}{/Control}');
    expect(issued).toEqual([]);

    await user.clear(screen.getByLabelText('Recibido'));
    await user.type(screen.getByLabelText('Recibido'), '5000');
    expect(within(totals()).getByText(/1\.700/)).toBeVisible();
    await user.keyboard('{Control>}{Enter}{/Control}');

    expect(await screen.findByText('TIQ-1 cobrada con el recibo RC-7')).toBeVisible();
    expect(issued).toEqual([expect.objectContaining({ partyId: 'pa-1', issue: true, payments: [{ method: 'cash', amount: '3300' }] })]);
    expect(within(totals()).getByText(/1\.700/)).toBeVisible();
    expect(screen.getByRole('combobox', { name: /código de barras/i })).toHaveFocus();

    // El siguiente cliente empieza con el cobro en blanco: paga justo.
    await scan(user, false);
    expect(screen.getByLabelText('Recibido')).toHaveValue('');
    await waitFor(() => expect(collectButton()).toBeEnabled());
    await user.click(collectButton());
    await waitFor(() => expect(issued).toHaveLength(2));
    expect(issued[1]).toMatchObject({ payments: [{ method: 'cash', amount: '3300' }] });
  });

  it('propone el vendedor del cliente y deja elegir otro o ninguno', async () => {
    const seller = (id: string, displayName: string) => ({ ...party, id, displayName, kind: 'person', roles: ['salesperson'] });
    const { issued, user } = setup({
      'GET /parties': ({ url }) => [200, {
        items: url.searchParams.get('role') === 'salesperson' ? [seller('v-1', 'Luis Rojas'), seller('v-2', 'Marta Díaz')] : [party],
        nextCursor: null,
      }],
      'GET /parties/pa-1': () => [200, { party, roles: [{ role: 'customer', isActive: true, salespersonId: 'v-1' }], contacts: [], addresses: [] }],
    });
    renderApp('/sales/pos');
    await scan(user);
    const select = screen.getByLabelText('Vendedor');
    await waitFor(() => expect(select).toHaveDisplayValue('Luis Rojas (asignado al cliente)'));
    const issueWith = async (name: string, count: number) => {
      await user.selectOptions(select, name);
      await waitFor(() => expect(collectButton()).toBeEnabled());
      await user.click(collectButton());
      await waitFor(() => expect(issued).toHaveLength(count));
    };

    await issueWith('Marta Díaz', 1);
    expect(issued[0]).toMatchObject({ salespersonId: 'v-2' });
    expect(issued[0]).not.toHaveProperty('withoutSalesperson');

    await scan(user, false);
    await issueWith('Sin vendedor', 2);
    expect(issued[1]).toMatchObject({ withoutSalesperson: true });
    expect(issued[1]).not.toHaveProperty('salespersonId');

    // El asignado no se envía: lo resuelve la Api.
    await scan(user, false);
    await issueWith('Luis Rojas (asignado al cliente)', 3);
    expect(issued[2]).not.toHaveProperty('salespersonId');
    expect(issued[2]).not.toHaveProperty('withoutSalesperson');
  });

  it('completa en pesos lo que no alcanza en dólares, con el valor que calcula la Api', async () => {
    const asked: string[] = [];
    const { issued, user } = setup({
      'GET /receivables/receipts/conversion': ({ url }) => {
        asked.push(url.searchParams.toString());
        return [200, { amount: '2061.73', rate: '4123.4567' }];
      },
    });
    renderApp('/sales/pos');
    await scan(user);
    await user.selectOptions(await screen.findByLabelText('Moneda'), 'USD');
    await user.click(screen.getByLabelText('Recibido'));
    await user.paste('0.5');
    expect(await screen.findByText(/Faltan.*1\.238,27/)).toBeVisible();
    await user.click(screen.getByRole('button', { name: 'Agregar medio de pago' }));
    await user.type(screen.getByLabelText('Referencia'), 'V-9');
    await waitFor(() => expect(collectButton()).toBeEnabled());
    await user.click(collectButton());

    await waitFor(() => expect(issued).toHaveLength(1));
    expect(issued[0]).toMatchObject({ payments: [{ method: 'cash', amount: '0.5', currency: 'USD' }, { method: 'card', amount: '1238.27', reference: 'V-9' }] });
    expect([...new Set(asked)]).toEqual(['branchId=b-1&from=USD&to=COP&amount=0.5']);
  });

  it('si el cobro falla, muestra por qué y conserva la venta y lo recibido', async () => {
    const { user } = setup({ 'POST /sales/pos-tickets': () => problem(409, 'receivables.cash_session.required') });
    renderApp('/sales/pos');
    await scan(user);
    await user.type(await screen.findByLabelText('Recibido'), '5000');
    await waitFor(() => expect(collectButton()).toBeEnabled());
    await user.click(collectButton());

    expect(await screen.findByRole('alert')).toHaveTextContent(/turno/i);
    expect(screen.getByLabelText('Recibido')).toHaveValue('5000');
    expect(screen.getByLabelText('Cantidad de LECHE · Leche entera')).toHaveValue('1');
    expect(screen.queryByText(/cobrada con el recibo/)).not.toBeInTheDocument();
  });

  it('avisa si no hay turno abierto y lleva a la caja', async () => {
    const { user } = setup({ 'GET /receivables/cash-sessions/current': () => [204] });
    renderApp('/sales/pos');
    await scan(user);

    expect(await screen.findByText(/No tienes un turno de caja abierto/)).toBeVisible();
    expect(screen.getByRole('link', { name: 'Ir a mi caja' })).toHaveAttribute('href', '/receivables/cash');
    await waitFor(() => expect(collectButton()).toBeEnabled());
  });

  it('sin marcar «Cobrar ahora», o sin permiso para cobrar, solo emite', async () => {
    const { issued, user } = setup();
    renderApp('/sales/pos');
    await scan(user);
    await user.click(screen.getByLabelText('Cobrar ahora'));
    expect(screen.queryByLabelText('Recibido')).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: /^Emitir/ }));
    await waitFor(() => expect(issued).toHaveLength(1));
    expect(issued[0]).not.toHaveProperty('payments');
    expect(toastStore.get().map((x) => x.title)).toContain('Tiquete TIQ-1 emitido');
  });

  it('quien no puede cobrar lo sabe antes de emitir', async () => {
    setup({}, without('receivables.receipt.create'));
    renderApp('/sales/pos');
    expect(await screen.findByText('No tienes permiso para cobrar: la venta queda por cobrar.')).toBeVisible();
    expect(screen.queryByLabelText('Cobrar ahora')).not.toBeInTheDocument();
  });

  it('lista los tiquetes y enlaza a la venta', async () => {
    setup({ 'GET /sales/pos-tickets': () => [200, { items: [], nextCursor: null }] });
    renderApp('/sales/pos-tickets');
    expect(await screen.findByRole('heading', { name: 'Tiquetes de mostrador' })).toBeVisible();
    expect(screen.getByRole('link', { name: 'Venta de mostrador' })).toHaveAttribute('href', '/sales/pos');
  });
});

describe('Cobro en factura rápida', () => {
  const both = { ...cashier, permissions: [...cashier.permissions, permissions.invoiceCreate, permissions.invoiceRead] };

  it('cobra la factura de contado, y a crédito no lo ofrece', async () => {
    const { issued, user } = setup({}, both);
    renderApp('/sales/quick-invoice');
    await scan(user);
    await user.selectOptions(screen.getByLabelText('Forma de pago'), 'credit');
    expect(screen.queryByLabelText('Cobrar ahora')).not.toBeInTheDocument();
    await user.selectOptions(screen.getByLabelText('Forma de pago'), 'cash');
    await waitFor(() => expect(collectButton()).toBeEnabled());
    await user.click(collectButton());
    await waitFor(() => expect(issued).toHaveLength(1));
    expect(issued[0]).toMatchObject({ payment: { kind: 'cash' }, payments: [{ method: 'cash', amount: '3300' }] });
  });

  it('un borrador se guarda y se cobra al emitirlo', async () => {
    const bodies: unknown[] = [];
    const draft = sale({ lines: [{ productId: 'p-1', quantity: '1' }] } as unknown as SalesDraft);
    const { user } = setup({
      'GET /sales/invoices/d-1': () => [200, { ...draft, globalDiscountPercent: '0', salespersonId: null, lines: draft.lines.map((l) => ({ ...l, sourceLineId: null, discountPercent: '0' })) }],
      'PUT /sales/invoices/d-1': ({ body }) => { bodies.push(body); return [200, { ...draft, header: { ...draft.header, rowVersion: 2 } }]; },
      'POST /sales/invoices/d-1/issue': ({ body }) => {
        bodies.push(body);
        return [200, { ...draft, header: { ...draft.header, status: 'issued', number: 'FAC-1' }, receipt: { id: 'r-1', number: 'RC-7' } }];
      },
      'GET /sales/invoices': () => [200, { items: [], nextCursor: null }],
    }, both);
    const router = renderApp('/sales/invoices/d-1/edit');
    await waitFor(() => expect(collectButton()).toBeEnabled(), { timeout: 3000 });
    await user.click(collectButton());

    await waitFor(() => expect(router.state.location.pathname).toBe('/sales/invoices'));
    expect(bodies[0]).not.toHaveProperty('payments');
    expect(bodies[1]).toEqual({ rowVersion: 2, payments: [{ method: 'cash', amount: '3300' }] });
  });
});
