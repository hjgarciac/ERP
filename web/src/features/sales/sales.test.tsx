import { act, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { permissions, type ProductHit, type SalesDocument, type SalesDraft } from './api';
import type { CurrentIdentity } from '@/shared/auth/me';
import { mockApi, problem, renderApp, type Handler } from '@/test/app';
import { toastStore } from '@/shared/ui/toast-store';

const toasts = () => toastStore.get().map((x) => x.title);

const me: CurrentIdentity = {
  userId: 'sub-1',
  tenantId: 't-1',
  username: 'ana@example.com',
  email: 'ana@example.com',
  displayName: 'Ana Pérez',
  language: 'es-CO',
  timeZone: 'America/Bogota',
  permissions: Object.values(permissions),
  modules: ['sales'],
  features: [],
  flags: [],
};

const context: Record<string, Handler> = {
  'GET /organization/context': () => [
    200,
    {
      companies: [{ id: 'c-1', legalName: 'Empresa', baseCurrency: 'COP', isActive: true }],
      branches: [{ id: 'b-1', companyId: 'c-1', code: 'BOG', name: 'Bogotá', timeZone: 'America/Bogota', isActive: true }],
      warehouses: [
        { id: 'w-a', branchId: 'b-1', code: 'A1', name: 'Principal', type: 'normal', isActive: true },
        { id: 'w-t', branchId: 'b-1', code: 'TR', name: 'Tránsito', type: 'transit', isActive: true },
      ],
    },
  ],
  'GET /parties': ({ url }) => [
    200,
    {
      items:
        url.searchParams.get('role') === 'salesperson'
          ? [salesperson('v-1', 'Luis Rojas'), salesperson('v-2', 'Marta Díaz'), salesperson('v-3', 'De otra empresa', 'c-2')]
          : [customerItem('pa-1', 'Tienda Uno', '900100')],
      nextCursor: null,
    },
  ],
  'GET /parties/pa-1': () => customerDetail('pa-1', 'Tienda Uno', '900100'),
};

function customerItem(id: string, displayName: string, idNumber: string) {
  return { id, companyId: null, kind: 'organization', idType: 'tax_id', idNumber, idCheckDigit: null, displayName, tradeName: null, isActive: true, roles: ['customer'] };
}

function salesperson(id: string, displayName: string, companyId: string | null = null) {
  return { ...customerItem(id, displayName, id), companyId, kind: 'person', roles: ['salesperson'] };
}

/** Ficha del cliente con su vendedor asignado, si tiene. */
function customerDetail(id: string, displayName: string, idNumber: string, salespersonId: string | null = null): [number, unknown] {
  return [200, { party: { id, displayName, idNumber }, roles: [{ role: 'customer', isActive: true, salespersonId }], contacts: [], addresses: [] }];
}

const milk: ProductHit = {
  productId: 'p-1', sku: 'LECHE', name: 'Leche entera', type: 'stockable', unit: 'unit', baseUnit: 'unit',
  unitPrice: '3300', priceCurrency: 'COP', priceIncludesTax: false, available: '2', byBarcode: true,
};

/** Lo que devolvería la Api para el borrador: precio fijo de 3.300 por unidad, sin impuestos. */
function calculated(body: SalesDraft, reference?: { currency: string; rate: string }): SalesDocument {
  const lines = body.lines.map((line, index) => ({
    id: `l-${index}`, lineNumber: index + 1, productId: line.productId, variantId: null, description: 'Leche entera',
    quantity: line.quantity, unit: 'unit', quantityBase: line.quantity, unitPrice: '3300', referenceUnitPrice: null, priceIncludesTax: false,
    isManualPrice: false, discountPercent: line.discountPercent ?? '0', discountAmount: '0', gross: '0', discount: '0', net: '0', tax: '0',
    total: String(3300 * Number(line.quantity)), sourceLineId: null, warehouseId: 'w-a', isKit: false,
  }));
  const total = lines.reduce((sum, l) => sum + Number(l.total), 0);
  return {
    header: {
      id: 'd-1', type: 'sales.invoice', status: 'draft', companyId: 'c-1', branchId: 'b-1', partyId: null, number: null, documentDate: null,
      issuedAt: null, currency: 'COP', baseCurrency: 'COP', exchangeRate: '1', referenceCurrency: reference?.currency ?? null,
      referenceRate: reference?.rate ?? null, referenceRateFixed: false, subtotal: String(total), discountTotal: '0', netTotal: String(total),
      taxTotal: '0', withholdingTotal: '0', roundingAdjustment: '0', total: String(total), payableTotal: String(total), baseTotal: String(total),
      referenceTotal: reference ? String(total / Number(reference.rate)) : null, rowVersion: 1,
    },
    notes: null, statusReason: null, paymentKind: 'cash', creditDays: 0, installmentCount: 0, intervalDays: 0, salespersonId: null,
    priceListId: null, globalDiscountPercent: '0', validUntil: null, lines, taxes: [], installments: [], approvals: [], pending: null,
  } as unknown as SalesDocument;
}

const lookup: Handler = ({ url }) => [200, url.searchParams.get('q') === '7701234567890' ? [milk] : []];

/** La Api exige el cliente para calcular y emitir. */
async function chooseCustomer(user: ReturnType<typeof userEvent.setup>) {
  const select = await screen.findByLabelText('Cliente');
  await screen.findByRole('option', { name: 'Tienda Uno · 900100' });
  await user.selectOptions(select, 'pa-1');
}

describe('Factura rápida', () => {
  it('se maneja con el teclado: escanea, ajusta la cantidad, avisa del stock y emite con Ctrl+Enter', async () => {
    const issued: { body: unknown; key: boolean }[] = [];
    mockApi(me, {
      ...context,
      'GET /sales/products/lookup': lookup,
      'POST /sales/invoices/calculate': ({ body }) => [200, calculated(body as SalesDraft)],
      'POST /sales/invoices': ({ body, key }) => {
        issued.push({ body, key: Boolean(key) });
        return [201, { ...calculated(body as SalesDraft), header: { ...calculated(body as SalesDraft).header, status: 'issued', number: 'FAC-1' } }];
      },
    });
    const user = userEvent.setup();
    renderApp('/sales/quick-invoice');

    const search = await screen.findByRole('combobox', { name: /código de barras/i });
    await waitFor(() => expect(search).toHaveFocus());
    await chooseCustomer(user);
    await user.type(search, '7701234567890{Enter}');

    const quantity = await screen.findByLabelText('Cantidad de LECHE · Leche entera');
    expect(search).toHaveValue('');
    await user.click(quantity);
    await user.keyboard('++');
    expect(quantity).toHaveValue('3');
    expect(await screen.findByText('Solo hay 2 disponibles en el almacén.')).toBeVisible();
    const totals = screen.getByRole('complementary', { name: 'Totales' });
    await waitFor(() => expect(within(totals).getAllByText(/9\.900/)).toHaveLength(2));

    await user.keyboard('{Control>}{Enter}{/Control}');

    await waitFor(() => expect(issued).toHaveLength(1));
    expect(issued[0]).toEqual({
      body: expect.objectContaining({
        branchId: 'b-1', partyId: 'pa-1', warehouseId: 'w-a', issue: true, payment: expect.objectContaining({ kind: 'cash' }) as unknown,
        lines: [{ productId: 'p-1', quantity: '3', discountPercent: '0' }],
      }) as unknown,
      key: true,
    });
    await waitFor(() => expect(toasts()).toContain('Factura FAC-1 emitida'));
    expect(screen.queryByLabelText('Cantidad de LECHE · Leche entera')).not.toBeInTheDocument();
  });

  it('sin cliente pide elegirlo y no calcula ni emite', async () => {
    const calls = mockApi(me, { ...context, 'GET /sales/products/lookup': lookup });
    const user = userEvent.setup();
    renderApp('/sales/quick-invoice');

    await user.type(await screen.findByRole('combobox', { name: /código de barras/i }), '7701234567890{Enter}');

    expect(await screen.findByText('Elige el cliente para ver los totales y emitir.')).toBeVisible();
    expect(screen.getByRole('button', { name: /Emitir/ })).toBeDisabled();
    await user.keyboard('{Control>}{Enter}{/Control}');
    expect(calls.filter((c) => c.startsWith('POST /sales'))).toEqual([]);
    expect(screen.queryByRole('button', { name: 'Crear cliente' })).not.toBeInTheDocument();
  });

  it('crea el cliente que no existe con lo buscado, le da el rol y lo deja elegido; si el rol falla reintenta solo el rol', async () => {
    const created: unknown[] = [];
    const roles: unknown[] = [];
    mockApi(
      { ...me, permissions: [...me.permissions, 'parties.parties.manage'] },
      {
        ...context,
        'GET /parties': ({ url }) => (url.searchParams.get('search') ? [200, { items: [], nextCursor: null }] : context['GET /parties']!({ body: null, url, key: null })),
        'GET /parties/options': () => [
          200,
          {
            perCompany: false,
            idTypes: [{ code: 'tax_id', name: 'Identificación tributaria', country: null, kinds: ['person', 'organization'], hasCheckDigit: true, digitsOnly: false, help: null }],
            roles: ['customer'], currencies: ['COP'], priceLists: [], taxAttributes: [],
          },
        ],
        'POST /parties': ({ body }) => {
          created.push(body);
          return [201, {
            id: 'pa-9', companyId: null, kind: 'organization', idType: 'tax_id', idNumber: '900200', idCheckDigit: null, firstName: null, middleName: null,
            lastName: null, secondLastName: null, legalName: 'Tienda Nueva', tradeName: null, displayName: 'Tienda Nueva', isActive: true, rowVersion: 1,
          }];
        },
        'PUT /parties/pa-9/roles/customer': ({ body }) => {
          roles.push(body);
          return roles.length === 1 ? problem(422, 'parties.role.invalid') : [200, {}];
        },
      },
    );
    const user = userEvent.setup();
    renderApp('/sales/quick-invoice');

    await user.type(await screen.findByLabelText('Buscar cliente por nombre o documento'), 'Tienda Nueva');
    expect(await screen.findByText('No hay clientes con «Tienda Nueva».')).toBeVisible();
    await user.click(screen.getByRole('button', { name: 'Crear cliente' }));

    const dialog = within(await screen.findByRole('dialog'));
    expect(await dialog.findByLabelText('Razón social')).toHaveValue('Tienda Nueva');
    await user.type(dialog.getByLabelText('Número de identificación'), '900200');
    await user.click(dialog.getByRole('button', { name: 'Guardar' }));
    await user.click(await dialog.findByRole('button', { name: 'Reintentar' }));

    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    expect(screen.getByLabelText('Cliente')).toHaveValue('pa-9');
    expect(screen.getByRole('option', { name: 'Tienda Nueva · 900200' })).toBeInTheDocument();
    expect(created).toEqual([expect.objectContaining({ kind: 'organization', idNumber: '900200', legalName: 'Tienda Nueva' })]);
    expect(roles).toHaveLength(2);
    expect(roles[1]).toMatchObject({ isActive: true, paymentTermDays: null, creditLimit: null, rowVersion: null });
  });

  it('suma todas las pulsaciones de + aunque lleguen antes de volver a pintar', async () => {
    mockApi(me, {
      ...context,
      'GET /sales/products/lookup': lookup,
      'POST /sales/invoices/calculate': ({ body }) => [200, calculated(body as SalesDraft)],
    });
    const user = userEvent.setup();
    renderApp('/sales/quick-invoice');

    await user.type(await screen.findByRole('combobox', { name: /código de barras/i }), '7701234567890{Enter}');
    const quantity = await screen.findByLabelText('Cantidad de LECHE · Leche entera');
    // Tres teclas en el mismo ciclo, como al mantener pulsado «+».
    act(() => {
      for (let i = 0; i < 3; i++) quantity.dispatchEvent(new KeyboardEvent('keydown', { key: '+', bubbles: true, cancelable: true }));
    });

    expect(quantity).toHaveValue('4');
  });

  it('quita la línea con Supr y vuelve a la búsqueda', async () => {
    mockApi(me, {
      ...context,
      'GET /sales/products/lookup': lookup,
      'POST /sales/invoices/calculate': ({ body }) => [200, calculated(body as SalesDraft)],
    });
    const user = userEvent.setup();
    renderApp('/sales/quick-invoice');

    const search = await screen.findByRole('combobox', { name: /código de barras/i });
    await user.type(search, '7701234567890{Enter}');
    await user.click(await screen.findByLabelText('Cantidad de LECHE · Leche entera'));
    await user.keyboard('{End}{Delete}');

    expect(screen.queryByLabelText('Cantidad de LECHE · Leche entera')).not.toBeInTheDocument();
    await waitFor(() => expect(search).toHaveFocus());
  });

  it('cuando el descuento supera el límite ofrece pedir la aprobación del borrador', async () => {
    let requested: unknown = null;
    mockApi(me, {
      ...context,
      'GET /sales/products/lookup': lookup,
      'POST /sales/invoices/calculate': ({ body }) => [200, calculated(body as SalesDraft)],
      'POST /sales/invoices': () => problem(409, 'sales.discount.approval_required', { args: { required: 15, documentId: 'd-9' } }),
      'POST /sales/invoices/d-9/approvals': ({ body }) => {
        requested = body;
        return [200, { id: 'a-1', documentId: 'd-9', kind: 'discount', requestedValue: '15', currency: null, status: 'pending' }];
      },
    });
    const user = userEvent.setup();
    renderApp('/sales/quick-invoice');
    await chooseCustomer(user);

    await user.type(await screen.findByRole('combobox', { name: /código de barras/i }), '7701234567890{Enter}');
    await user.type(await screen.findByLabelText('Descuento en % de LECHE · Leche entera'), '{Backspace}15');
    await user.click(await screen.findByRole('button', { name: /Emitir/ }));

    expect(await screen.findByText('El descuento de 15 % supera tu límite. Solicita la aprobación de descuento.')).toBeVisible();
    await user.click(screen.getByRole('button', { name: 'Solicitar aprobación del descuento' }));

    await waitFor(() => expect(requested).toEqual({ kind: 'discount', note: null }));
    await waitFor(() => expect(toasts()).toContain('Solicitud enviada'));
  });

  it('en bimonetario muestra los dos totales y que la tasa se fija al emitir', async () => {
    mockApi(me, {
      ...context,
      'GET /sales/products/lookup': lookup,
      'POST /sales/invoices/calculate': ({ body }) => [200, calculated(body as SalesDraft, { currency: 'USD', rate: '4000' })],
    });
    const user = userEvent.setup();
    renderApp('/sales/quick-invoice');
    await chooseCustomer(user);

    await user.type(await screen.findByRole('combobox', { name: /código de barras/i }), '7701234567890{Enter}');

    const totals = await screen.findByRole('complementary', { name: 'Totales' });
    expect(await within(totals).findByText('Total en USD')).toBeVisible();
    expect(within(totals).getByText(/0,83/)).toBeVisible();
    expect(within(totals).getByText(/la tasa se fija al emitir/)).toBeVisible();
  });

  it('muestra completa una tasa menor que 1 (referencia en una moneda de menos valor)', async () => {
    mockApi(me, {
      ...context,
      'GET /sales/products/lookup': lookup,
      'POST /sales/invoices/calculate': ({ body }) => [200, calculated(body as SalesDraft, { currency: 'EUR', rate: '0.0002500000' })],
    });
    const user = userEvent.setup();
    renderApp('/sales/quick-invoice');
    await chooseCustomer(user);

    await user.type(await screen.findByRole('combobox', { name: /código de barras/i }), '7701234567890{Enter}');

    const totals = await screen.findByRole('complementary', { name: 'Totales' });
    expect(await within(totals).findByText('Estimado a 1 EUR = 0,00025 COP; la tasa se fija al emitir.')).toBeVisible();
  });
});

describe('Vendedor de la venta', () => {
  /** Dos clientes: Tienda Uno, de Luis; Tienda Dos, sin vendedor. */
  const twoCustomers: Record<string, Handler> = {
    ...context,
    'GET /parties': (request) =>
      request.url.searchParams.get('role') === 'salesperson'
        ? context['GET /parties']!(request)
        : [200, { items: [customerItem('pa-1', 'Tienda Uno', '900100'), customerItem('pa-2', 'Tienda Dos', '900200')], nextCursor: null }],
    'GET /parties/pa-1': () => customerDetail('pa-1', 'Tienda Uno', '900100', 'v-1'),
    'GET /parties/pa-2': () => customerDetail('pa-2', 'Tienda Dos', '900200'),
    'GET /sales/products/lookup': lookup,
  };

  /** Lo que se envía del vendedor en el último cálculo. */
  function open() {
    const sent: SalesDraft[] = [];
    mockApi(me, {
      ...twoCustomers,
      'POST /sales/invoices/calculate': ({ body }) => {
        sent.push(body as SalesDraft);
        return [200, calculated(body as SalesDraft)];
      },
    });
    renderApp('/sales/quick-invoice');
    return () => {
      const last = sent.at(-1);
      return last && { partyId: last.partyId, salespersonId: last.salespersonId, withoutSalesperson: last.withoutSalesperson };
    };
  }

  it('propone el del cliente, deja elegir otro o ninguno, y vuelve a proponer al cambiar de cliente', async () => {
    const lastSent = open();
    const user = userEvent.setup();
    await chooseCustomer(user);
    await user.type(await screen.findByRole('combobox', { name: /código de barras/i }), '7701234567890{Enter}');

    const select = screen.getByLabelText('Vendedor');
    expect(await within(select).findByRole('option', { name: 'Luis Rojas (asignado al cliente)' })).toBeInTheDocument();
    expect(select).toHaveDisplayValue('Luis Rojas (asignado al cliente)');
    expect(within(select).queryByRole('option', { name: 'De otra empresa' })).not.toBeInTheDocument();
    // Sin elegirlo no se envía: lo resuelve la Api.
    await waitFor(() => expect(lastSent()).toEqual({ partyId: 'pa-1', salespersonId: undefined, withoutSalesperson: undefined }));

    await user.selectOptions(select, 'Marta Díaz');
    await waitFor(() => expect(lastSent()).toEqual({ partyId: 'pa-1', salespersonId: 'v-2', withoutSalesperson: undefined }));

    await user.selectOptions(select, 'Sin vendedor');
    await waitFor(() => expect(lastSent()).toEqual({ partyId: 'pa-1', salespersonId: undefined, withoutSalesperson: true }));

    await user.selectOptions(select, 'Marta Díaz');
    await user.selectOptions(screen.getByLabelText('Cliente'), 'pa-2');
    await waitFor(() => expect(select).toHaveDisplayValue('Sin vendedor'));
    expect(within(select).getAllByRole('option', { name: 'Sin vendedor' })).toHaveLength(1);
    await waitFor(() => expect(lastSent()).toEqual({ partyId: 'pa-2', salespersonId: undefined, withoutSalesperson: undefined }));
  });

  it('el detalle muestra el vendedor', async () => {
    const base = calculated({ branchId: 'b-1', partyId: 'pa-1', payment: { kind: 'cash' }, lines: [{ productId: 'p-1', quantity: '1' }] });
    const header = { ...base.header, id: 'f-1', number: 'FV-1', status: 'issued' };
    mockApi(me, {
      ...context,
      'GET /sales/invoices': () => [200, { items: [header], nextCursor: null }],
      'GET /sales/invoices/f-1': () => [200, { ...base, header, salespersonId: 'v-1', salespersonName: 'Luis Rojas' }],
    });
    const user = userEvent.setup();
    renderApp('/sales/invoices');

    await user.click(await screen.findByRole('button', { name: 'Ver FV-1' }));

    expect(await within(await screen.findByRole('dialog')).findByText('Luis Rojas')).toBeVisible();
  });
});

describe('Lista de cotizaciones', () => {
  it('muestra el total de unidades de cada cotización', async () => {
    const base = calculated({ branchId: 'b-1', partyId: null, payment: { kind: 'cash' }, lines: [{ productId: 'p-1', quantity: '1' }] }).header;
    mockApi(me, {
      ...context,
      'GET /sales/quotes': () => [
        200,
        { items: [{ ...base, id: 'q-1', number: 'COT-1', status: 'issued', units: '1250.5' }, { ...base, id: 'q-2', number: 'COT-2', status: 'issued', units: null }], nextCursor: null },
      ],
    });
    renderApp('/sales/quotes');

    expect(await screen.findByRole('columnheader', { name: 'Unidades' })).toBeVisible();
    await screen.findByText('COT-1');
    const row = (number: string) => screen.getAllByRole('row').find((r) => within(r).queryByText(number))!;
    expect(within(row('COT-1')).getByText('1.250,5')).toBeVisible();
    // Sin el dato, un guion.
    expect(within(row('COT-2')).getAllByText('—').length).toBeGreaterThan(0);
  });
});

describe('Lista de facturas: cliente, vencimiento y estado', () => {
  it('muestra de quién es y cuándo vence cada factura, abre el detalle con un clic en la fila y filtra por cliente', async () => {
    const user = userEvent.setup();
    const base = calculated({ branchId: 'b-1', partyId: null, payment: { kind: 'cash' }, lines: [{ productId: 'p-1', quantity: '1' }] }).header;
    const credit = { ...base, id: 'f-1', number: 'FV-1', status: 'issued', partyId: 'pa-1', customerName: 'Tienda Uno', customerIdNumber: '900100', dueDate: '2027-01-17' };
    const voided = { ...base, id: 'f-2', number: 'FV-2', status: 'voided', partyId: null, customerName: null, customerIdNumber: null, dueDate: null };
    const calls = mockApi(me, {
      ...context,
      'GET /parties/pa-1': () => [200, { party: { id: 'pa-1', displayName: 'Tienda Uno', idNumber: '900100' }, roles: [], contacts: [], addresses: [] }],
      'GET /sales/invoices': ({ url }) => [200, { items: url.searchParams.get('partyId') === 'pa-1' ? [credit] : [credit, voided], nextCursor: null }],
      'GET /sales/invoices/f-1': () => [200, { ...calculated({ branchId: 'b-1', partyId: 'pa-1', payment: { kind: 'credit' }, lines: [{ productId: 'p-1', quantity: '1' }] }), header: credit }],
    });
    renderApp('/sales/invoices');

    await screen.findByText('FV-1');
    const row = (number: string) => screen.getAllByRole('row').find((r) => within(r).queryByText(number))!;
    expect(within(row('FV-1')).getByText('Tienda Uno')).toBeVisible();
    expect(within(row('FV-1')).getByText('900100')).toBeVisible();
    expect(within(row('FV-1')).getByText('17/01/2027')).toBeVisible();
    expect(within(row('FV-1')).getByText('Emitido')).toHaveClass('text-sky-800');
    expect(within(row('FV-2')).getByText('Anulado')).toHaveClass('text-red-800');

    await user.click(within(row('FV-1')).getByText('Tienda Uno'));
    const dialog = await screen.findByRole('dialog');
    expect(await within(dialog).findByText('Tienda Uno · 900100')).toBeVisible();
    expect(within(dialog).getByText(/vence el 17\/01\/2027/)).toBeVisible();
    await user.keyboard('{Escape}');

    await user.type(screen.getByRole('combobox', { name: 'Cliente' }), 'tienda');
    await user.click(await screen.findByRole('option', { name: 'Tienda Uno · 900100' }));
    await waitFor(() => expect(calls.at(-1)).toMatch(/partyId=pa-1/));
    await waitFor(() => expect(screen.queryByText('FV-2')).not.toBeInTheDocument());
  });

  it('abre con el cliente de la dirección y muestra su nombre', async () => {
    mockApi(me, {
      ...context,
      'GET /parties/01a27195-6ea8-7194-b864-c59a7eb1c3cd': () => [
        200,
        { party: { id: '01a27195-6ea8-7194-b864-c59a7eb1c3cd', displayName: 'Tienda Uno', idNumber: '900100' }, roles: [], contacts: [], addresses: [] },
      ],
      'GET /sales/invoices': () => [200, { items: [], nextCursor: null }],
    });
    renderApp('/sales/invoices?customer=01a27195-6ea8-7194-b864-c59a7eb1c3cd');

    expect(await screen.findByText('Tienda Uno · 900100')).toBeVisible();
    expect(screen.getByRole('button', { name: 'Quitar el filtro de Cliente' })).toBeVisible();
  });
});

describe('Lista de facturas', () => {
  it('busca por número y fechas, abre con los filtros de la dirección y los guarda en ella', async () => {
    const user = userEvent.setup();
    const base = calculated({ branchId: 'b-1', partyId: null, payment: { kind: 'cash' }, lines: [{ productId: 'p-1', quantity: '1' }] }).header;
    const calls = mockApi(me, {
      ...context,
      'GET /sales/invoices': ({ url }) => [
        200,
        { items: url.searchParams.get('number') === 'prb7' ? [{ ...base, id: 'i-7', number: 'PRB-7', status: 'issued' }] : [], nextCursor: null },
      ],
    });
    const router = renderApp('/sales/invoices?dateFrom=2026-12-01&dateTo=no-es-fecha');

    expect(await screen.findByLabelText('Fecha desde')).toHaveValue('2026-12-01');
    expect(screen.getByLabelText('Fecha hasta')).toHaveValue('');
    await waitFor(() => expect(calls).toContainEqual(expect.stringMatching(/^GET \/sales\/invoices\?.*from=2026-12-01/)));
    expect(calls.join(' ')).not.toContain('to=');

    await user.type(screen.getByLabelText('Número'), 'prb7');
    expect(await screen.findByText('PRB-7')).toBeVisible();
    expect(calls.at(-1)).toMatch(/number=prb7/);
    await waitFor(() => expect(router.state.location.search).toEqual({ number: 'prb7', dateFrom: '2026-12-01' }));

    await user.click(screen.getByRole('button', { name: 'Limpiar filtros' }));
    expect(await screen.findByText('Aún no hay registros.')).toBeVisible();
    await waitFor(() => expect(router.state.location.search).toEqual({}));
  });
});

describe('Pedidos', () => {
  it('la lista de pedidos dice cuánto se ha facturado de cada uno', async () => {
    const base = calculated({ branchId: 'b-1', partyId: null, payment: { kind: 'cash' }, lines: [{ productId: 'p-1', quantity: '1' }] }).header;
    const order = (id: string, number: string | null, status: string, invoicing: string | null) => ({ ...base, id, number, status, type: 'sales.order', invoicing });
    mockApi(me, {
      ...context,
      'GET /sales/orders': () => [
        200,
        {
          items: [order('o-1', 'PED-1', 'issued', 'full'), order('o-2', 'PED-2', 'issued', 'partial'), order('o-3', 'PED-3', 'issued', 'none'), order('o-4', null, 'draft', null)],
          nextCursor: null,
        },
      ],
    });
    renderApp('/sales/orders');

    await screen.findByText('PED-1');
    const statusOf = (number: string) => within(screen.getAllByRole('row').find((r) => within(r).queryByText(number))!).getAllByText(/^(Emitido|Borrador|Sin facturar|Facturado.*)$/).map((e) => e.textContent);
    await waitFor(() => expect(statusOf('PED-1')).toEqual(['Emitido', 'Facturado']));
    expect(statusOf('PED-2')).toEqual(['Emitido', 'Facturado en parte']);
    expect(statusOf('PED-3')).toEqual(['Emitido', 'Sin facturar']);
    // El borrador no lleva estado de facturación.
    expect(screen.getAllByText(/^(Sin facturar|Facturado.*)$/)).toHaveLength(3);
  });

  it('muestra lo pendiente y factura el resto', async () => {
    let invoiced: unknown = null;
    const order = calculated({ branchId: 'b-1', partyId: null, payment: { kind: 'cash' }, lines: [{ productId: 'p-1', quantity: '10' }] });
    const detail = {
      ...order,
      header: { ...order.header, id: 'o-1', type: 'sales.order', status: 'issued', number: 'PED-1' },
      pending: [{ lineId: 'l-0', lineNumber: 1, ordered: '10', invoiced: '4', pending: '6' }],
    };
    mockApi(me, {
      ...context,
      'GET /sales/orders': () => [200, { items: [detail.header], nextCursor: null }],
      'GET /sales/orders/o-1': () => [200, detail],
      'POST /sales/invoices/from-order': ({ body }) => {
        invoiced = body;
        return [201, detail];
      },
    });
    const user = userEvent.setup();
    renderApp('/sales/orders');

    await user.click(await screen.findByRole('button', { name: 'Ver PED-1' }));
    const dialog = await screen.findByRole('dialog');
    expect(within(dialog).getByRole('heading', { name: 'Pedido' })).toBeVisible();
    expect(await within(dialog).findByRole('cell', { name: '6' })).toBeVisible();
    await user.click(within(dialog).getByRole('button', { name: 'Facturar lo pendiente' }));

    await waitFor(() => expect(invoiced).toEqual({ orderId: 'o-1', lines: null, issue: true }));
  });

  it('muestra los lotes reservados y no deja anular un pedido ya facturado', async () => {
    const order = calculated({ branchId: 'b-1', partyId: null, payment: { kind: 'cash' }, lines: [{ productId: 'p-1', quantity: '6' }] });
    const detail = {
      ...order,
      header: { ...order.header, id: 'o-1', type: 'sales.order', status: 'issued', number: 'PED-1', invoicing: 'partial' },
      lines: order.lines.map((l) => ({
        ...l,
        lots: [
          { productId: 'p-1', lotNumber: 'PRONTO', expiresOn: '2026-12-28', quantity: '3', reserved: true },
          { productId: 'p-1', lotNumber: 'TARDE', expiresOn: null, quantity: '3', reserved: true },
        ],
      })),
      pending: [{ lineId: 'l-0', lineNumber: 1, ordered: '6', invoiced: '4', pending: '2' }],
    };
    mockApi(me, {
      ...context,
      'GET /sales/orders': () => [200, { items: [detail.header], nextCursor: null }],
      'GET /sales/orders/o-1': () => [200, detail],
    });
    const user = userEvent.setup();
    renderApp('/sales/orders');

    await user.click(await screen.findByRole('button', { name: 'Ver PED-1' }));
    const dialog = await screen.findByRole('dialog');
    expect(await within(dialog).findByText(/^Reservado: lote PRONTO · vence 28\/12\/2026 · 3$/)).toBeVisible();
    expect(within(dialog).getByText('Reservado: lote TARDE · vence sin fecha · 3')).toBeVisible();
    expect(within(dialog).queryByRole('button', { name: 'Cancelar pedido' })).toBeNull();
  });
});

describe('Aprobaciones de venta', () => {
  it('muestra de qué documento, cliente y vendedor es cada solicitud, y la aprueba', async () => {
    let decided: unknown = null;
    mockApi(me, {
      'GET /sales/discount-approvals': () => [
        200,
        {
          items: [{
            id: 'a-1', documentId: 'd-9', kind: 'discount', requestedValue: '12.6', currency: null, status: 'pending', requestedBy: 'u-2',
            requestedAt: '2026-12-17T15:00:00Z', decidedBy: null, decidedAt: null, note: 'Cliente frecuente', rowVersion: 3,
            context: {
              documentType: 'sales.invoice', documentNumber: null, documentTotal: '3.93', documentCurrency: 'USD',
              partyName: 'Tienda Uno', requestedByName: 'Vendedora Prueba',
            },
          }],
          nextCursor: null,
        },
      ],
      'GET /sales/credit-approvals': () => [200, { items: [], nextCursor: null }],
      'POST /sales/discount-approvals/a-1/approve': ({ body }) => {
        decided = body;
        return [200, {}];
      },
    });
    const user = userEvent.setup();
    renderApp('/sales/approvals');

    const row = (await screen.findByText('Tienda Uno')).closest('tr')!;
    expect(within(row).getByText('Factura (borrador)')).toBeInTheDocument();
    expect(within(row).getByText('Vendedora Prueba')).toBeInTheDocument();
    expect(within(row).getByText(/US\$\s?3,93/)).toBeInTheDocument();

    await user.click(within(row).getByRole('button', { name: 'Aprobar 12,6 % de Factura (borrador)' }));

    await waitFor(() => expect(decided).toEqual({ note: null, rowVersion: 3 }));
    await waitFor(() => expect(toasts()).toContain('Solicitud aprobada'));
  });
});

describe('Cotizaciones y pedidos nuevos', () => {
  const emptyPage: Handler = () => [200, { items: [], nextCursor: null }];

  it('crea una cotización desde su lista, con vigencia, y la emite con Ctrl+Enter', async () => {
    const created: unknown[] = [];
    mockApi(me, {
      ...context,
      'GET /sales/quotes': emptyPage,
      'GET /sales/products/lookup': lookup,
      'POST /sales/quotes/calculate': ({ body }) => [200, calculated(body as SalesDraft)],
      'POST /sales/quotes': ({ body }) => {
        created.push(body);
        const quote = calculated(body as SalesDraft);
        return [201, { ...quote, header: { ...quote.header, type: 'sales.quote', status: 'issued', number: 'COT-1' } }];
      },
    });
    const user = userEvent.setup();
    const router = renderApp('/sales/quotes');

    await user.click(await screen.findByRole('link', { name: 'Nueva cotización' }));
    expect(await screen.findByRole('heading', { name: 'Nueva cotización' })).toBeVisible();
    await chooseCustomer(user);
    await user.type(screen.getByLabelText('Válida hasta'), '2027-01-31');
    await user.type(screen.getByRole('combobox', { name: /código de barras/i }), '7701234567890{Enter}');
    await screen.findByLabelText('Cantidad de LECHE · Leche entera');
    const totals = screen.getByRole('complementary', { name: 'Totales' });
    await waitFor(() => expect(within(totals).getAllByText(/3\.300/)).toHaveLength(2));

    await user.keyboard('{Control>}{Enter}{/Control}');

    await waitFor(() => expect(created).toHaveLength(1));
    expect(created[0]).toEqual(expect.objectContaining({ partyId: 'pa-1', validUntil: '2027-01-31', issue: true }));
    await waitFor(() => expect(toasts()).toContain('Cotización COT-1 emitida'));
    expect(await screen.findByRole('heading', { name: 'Cotizaciones' })).toBeVisible();
    await waitFor(() => expect(router.state.location.pathname).toBe('/sales/quotes'));
  });

  it('guarda un pedido como borrador sin emitirlo ni enviar vigencia', async () => {
    const created: unknown[] = [];
    mockApi(me, {
      ...context,
      'GET /sales/orders': emptyPage,
      'GET /sales/products/lookup': lookup,
      'POST /sales/orders/calculate': ({ body }) => [200, calculated(body as SalesDraft)],
      'POST /sales/orders': ({ body }) => {
        created.push(body);
        return [201, calculated(body as SalesDraft)];
      },
    });
    const user = userEvent.setup();
    const router = renderApp('/sales/orders/new');

    expect(await screen.findByRole('heading', { name: 'Nuevo pedido' })).toBeVisible();
    expect(screen.queryByLabelText('Válida hasta')).not.toBeInTheDocument();
    await chooseCustomer(user);
    await user.type(screen.getByRole('combobox', { name: /código de barras/i }), '7701234567890{Enter}');
    await screen.findByLabelText('Cantidad de LECHE · Leche entera');
    const save = screen.getByRole('button', { name: 'Guardar borrador' });
    await waitFor(() => expect(save).toBeEnabled());

    await user.click(save);

    await waitFor(() => expect(created).toHaveLength(1));
    expect(created[0]).toEqual(expect.objectContaining({ issue: false }));
    expect(created[0]).not.toHaveProperty('validUntil');
    await waitFor(() => expect(toasts()).toContain('Pedido guardado como borrador'));
    await waitFor(() => expect(router.state.location.pathname).toBe('/sales/orders'));
  });

  it('la factura rápida no ofrece guardar borrador', async () => {
    mockApi(me, context);
    renderApp('/sales/quick-invoice');

    expect(await screen.findByRole('heading', { name: 'Factura rápida' })).toBeVisible();
    expect(screen.queryByRole('button', { name: 'Guardar borrador' })).not.toBeInTheDocument();
  });
});

describe('Edición de borradores', () => {
  const emptyPage: Handler = () => [200, { items: [], nextCursor: null }];
  const party: Handler = () => [
    200,
    { party: { id: 'pa-1', displayName: 'Tienda Uno', idNumber: '900100' }, roles: [], contacts: [], addresses: [] },
  ];

  /** Cotización en borrador: 2 de leche con 5 %, a crédito 45 días, 3 % global, vigente al 15 de enero. */
  function draftQuote(status = 'draft'): SalesDocument {
    const base = calculated({ lines: [{ productId: 'p-1', quantity: '2.000000', discountPercent: '5.0000' }] } as SalesDraft);
    return {
      ...base,
      header: { ...base.header, id: 'q-1', type: 'sales.quote', status, partyId: 'pa-1', number: status === 'draft' ? null : 'COT-1', rowVersion: 7 },
      paymentKind: 'credit',
      creditDays: 45,
      globalDiscountPercent: '3.0000',
      validUntil: '2027-01-15',
    };
  }

  it('abre la cotización en borrador con todo lo que tenía y guarda los cambios sobre la misma', async () => {
    let saved: Record<string, unknown> | null = null;
    mockApi(me, {
      ...context,
      'GET /parties/pa-1': party,
      'GET /sales/quotes/q-1': () => [200, draftQuote()],
      'GET /sales/quotes': emptyPage,
      'POST /sales/quotes/calculate': ({ body }) => [200, calculated(body as SalesDraft)],
      'PUT /sales/quotes/q-1': ({ body }) => {
        saved = body as Record<string, unknown>;
        return [200, { ...draftQuote(), header: { ...draftQuote().header, rowVersion: 8 } }];
      },
    });
    const user = userEvent.setup();
    renderApp('/sales/quotes/q-1/edit');

    expect(await screen.findByRole('heading', { name: 'Editar cotización' })).toBeVisible();
    const quantity = await screen.findByLabelText('Cantidad de Leche entera');
    expect(quantity).toHaveValue('2');
    expect(screen.getByLabelText('Descuento en % de Leche entera')).toHaveValue('5');
    expect(screen.getByLabelText('Descuento global %')).toHaveValue('3');
    expect(screen.getByLabelText('Forma de pago')).toHaveValue('credit');
    expect(screen.getByLabelText('Días de crédito')).toHaveValue('45');
    expect(screen.getByLabelText(/Válida hasta/)).toHaveValue('2027-01-15');
    await waitFor(() => expect(screen.getByLabelText('Cliente')).toHaveValue('pa-1'));

    await user.click(quantity);
    await user.keyboard('+');
    await user.click(await screen.findByRole('button', { name: 'Guardar borrador' }));

    await waitFor(() =>
      expect(saved).toEqual({
        branchId: 'b-1',
        partyId: 'pa-1',
        warehouseId: 'w-a',
        payment: { kind: 'credit', creditDays: '45', installmentCount: 0, intervalDays: 0 },
        lines: [{ productId: 'p-1', quantity: '3', discountPercent: '5', unit: 'unit' }],
        globalDiscountPercent: '3',
        validUntil: '2027-01-15',
        // Se guardó sin vendedor: editarla no le pone el del cliente sin avisar.
        withoutSalesperson: true,
        rowVersion: 7,
      }),
    );
    expect(await screen.findByRole('heading', { name: 'Cotizaciones' })).toBeVisible();
  });

  it('emite desde la edición: guarda primero y emite con la versión que quedó', async () => {
    const calls: string[] = [];
    let issuedWith: unknown = null;
    mockApi(me, {
      ...context,
      'GET /parties/pa-1': party,
      // Tras emitir, el documento ya no es borrador: la pantalla no debe quedarse en «no editable».
      'GET /sales/quotes/q-1': () => [200, draftQuote(calls.includes('issue') ? 'issued' : 'draft')],
      'GET /sales/quotes': emptyPage,
      'POST /sales/quotes/calculate': ({ body }) => [200, calculated(body as SalesDraft)],
      'PUT /sales/quotes/q-1': () => {
        calls.push('PUT');
        return [200, { ...draftQuote(), header: { ...draftQuote().header, rowVersion: 8 } }];
      },
      'POST /sales/quotes/q-1/issue': ({ body }) => {
        calls.push('issue');
        issuedWith = body;
        return [200, draftQuote('issued')];
      },
    });
    const user = userEvent.setup();
    renderApp('/sales/quotes/q-1/edit');

    await screen.findByLabelText('Cantidad de Leche entera');
    await waitFor(() => expect(screen.getByRole('button', { name: /Emitir/ })).toBeEnabled());
    await user.keyboard('{Control>}{Enter}{/Control}');

    await waitFor(() => expect(calls).toEqual(['PUT', 'issue']));
    expect(issuedWith).toEqual({ rowVersion: 8 });
    await waitFor(() => expect(toasts()).toContain('Cotización COT-1 emitida'));
  });

  it('una cotización emitida no se edita y el detalle solo ofrece Editar en borrador', async () => {
    mockApi(me, {
      ...context,
      'GET /sales/quotes/q-1': () => [200, draftQuote('issued')],
    });
    renderApp('/sales/quotes/q-1/edit');
    expect(await screen.findByText(/ya no es un borrador/)).toBeVisible();
    expect(screen.queryByRole('button', { name: 'Guardar borrador' })).not.toBeInTheDocument();
  });

  it('el detalle de una cotización en borrador lleva a editarla', async () => {
    const draft = draftQuote();
    mockApi(me, {
      ...context,
      'GET /sales/quotes': () => [200, { items: [draft.header], nextCursor: null }],
      'GET /sales/quotes/q-1': () => [200, draft],
    });
    const user = userEvent.setup();
    renderApp('/sales/quotes');

    await user.click(await screen.findByRole('button', { name: 'Ver Borrador' }));
    const dialog = await screen.findByRole('dialog');
    expect(within(dialog).getByRole('link', { name: 'Editar' })).toHaveAttribute('href', '/sales/quotes/q-1/edit');
    expect(within(dialog).getByText('Almacén: A1 · Principal')).toBeVisible();
  });

  it('el detalle muestra el almacén de las líneas', async () => {
    const draft = draftQuote();
    const twoWarehouses = { ...draft, lines: [...draft.lines, { ...draft.lines[0]!, id: 'l-2', warehouseId: 'w-t' }] };
    mockApi(me, {
      ...context,
      'GET /sales/quotes': () => [200, { items: [draft.header], nextCursor: null }],
      'GET /sales/quotes/q-1': () => [200, twoWarehouses],
    });
    const user = userEvent.setup();
    renderApp('/sales/quotes');

    await user.click(await screen.findByRole('button', { name: 'Ver Borrador' }));
    const dialog = await screen.findByRole('dialog');
    expect(await within(dialog).findByText('Almacenes: A1 · Principal, TR · Tránsito')).toBeVisible();
  });
  /** Factura en borrador de 2 de leche; con `fromOrder`, sus líneas vienen de un pedido. */
  function draftInvoice(fromOrder = false): SalesDocument {
    const base = calculated({ lines: [{ productId: 'p-1', quantity: '2', discountPercent: '0' }] } as SalesDraft);
    return {
      ...base,
      header: { ...base.header, id: 'f-1', type: 'sales.invoice', partyId: 'pa-1', rowVersion: 4 },
      lines: base.lines.map((l) => ({ ...l, sourceLineId: fromOrder ? 'ol-1' : null })),
    };
  }

  it('conserva el vendedor guardado aunque ya no esté activo', async () => {
    let saved: Record<string, unknown> | null = null;
    mockApi(me, {
      ...context,
      'GET /sales/quotes/q-1': () => [200, { ...draftQuote(), salespersonId: 'v-9', salespersonName: 'Vendedor retirado' }],
      'GET /sales/quotes': emptyPage,
      'POST /sales/quotes/calculate': ({ body }) => [200, calculated(body as SalesDraft)],
      'PUT /sales/quotes/q-1': ({ body }) => {
        saved = body as Record<string, unknown>;
        return problem(400, 'sales.salesperson_invalid');
      },
    });
    const user = userEvent.setup();
    renderApp('/sales/quotes/q-1/edit');

    expect(await screen.findByLabelText('Vendedor')).toHaveDisplayValue('Vendedor retirado');
    await user.click(await screen.findByRole('button', { name: 'Guardar borrador' }));

    await waitFor(() => expect(saved).toMatchObject({ salespersonId: 'v-9' }));
    expect(await screen.findByText('El vendedor no es un tercero activo con ese rol en esta empresa.')).toBeVisible();
  });

  it('edita una factura en borrador y vuelve a la lista de facturas', async () => {
    let saved: Record<string, unknown> | null = null;
    mockApi(me, {
      ...context,
      'GET /parties/pa-1': party,
      'GET /sales/invoices/f-1': () => [200, draftInvoice()],
      'GET /sales/invoices': emptyPage,
      'POST /sales/invoices/calculate': ({ body }) => [200, calculated(body as SalesDraft)],
      'PUT /sales/invoices/f-1': ({ body }) => {
        saved = body as Record<string, unknown>;
        return [200, draftInvoice()];
      },
    });
    const user = userEvent.setup();
    renderApp('/sales/invoices/f-1/edit');

    expect(await screen.findByRole('heading', { name: 'Editar factura' })).toBeVisible();
    const quantity = await screen.findByLabelText('Cantidad de Leche entera');
    expect(quantity).toHaveValue('2');
    await user.click(quantity);
    await user.keyboard('-');
    await user.click(await screen.findByRole('button', { name: 'Guardar borrador' }));

    await waitFor(() => expect(saved).toMatchObject({ rowVersion: 4, lines: [{ productId: 'p-1', quantity: '1' }] }));
    await waitFor(() => expect(toasts()).toContain('Factura guardada en borrador'));
    expect(await screen.findByRole('heading', { name: 'Facturas' })).toBeVisible();
  });

  it('una factura en borrador hecha desde un pedido no se edita: sus líneas las fija el pedido', async () => {
    const linked = draftInvoice(true);
    mockApi(me, {
      ...context,
      'GET /sales/invoices': () => [200, { items: [linked.header], nextCursor: null }],
      'GET /sales/invoices/f-1': () => [200, linked],
    });
    const user = userEvent.setup();
    renderApp('/sales/invoices');

    await user.click(await screen.findByRole('button', { name: 'Ver Borrador' }));
    const dialog = await screen.findByRole('dialog');
    expect(within(dialog).getByRole('button', { name: 'Emitir' })).toBeVisible();
    expect(within(dialog).queryByRole('link', { name: 'Editar' })).not.toBeInTheDocument();
  });

  it('abierta directamente, la edición de un borrador enlazado explica por qué no se puede', async () => {
    mockApi(me, { ...context, 'GET /sales/invoices/f-1': () => [200, draftInvoice(true)] });
    renderApp('/sales/invoices/f-1/edit');
    expect(await screen.findByText(/vienen de otro documento/)).toBeVisible();
    expect(screen.queryByRole('button', { name: 'Guardar borrador' })).not.toBeInTheDocument();
  });
});
