import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { permissions, type SalesDocument } from './api';
import type { CurrentIdentity } from '@/shared/auth/me';
import { mockApi, problem, renderApp, type Handler } from '@/test/app';
import { toastStore } from '@/shared/ui/toast-store';

const toasts = () => toastStore.get().map((x) => x.title);
/** Las respuestas de error llegan después de varias escrituras simuladas: con la suite completa en paralelo tardan más. */
const slow = { timeout: 5000 };


const identity = (granted: string[]): CurrentIdentity => ({
  userId: 'sub-1',
  tenantId: 't-1',
  username: 'ana@example.com',
  email: 'ana@example.com',
  displayName: 'Ana Pérez',
  language: 'es-CO',
  timeZone: 'America/Bogota',
  permissions: granted,
  modules: ['sales'],
  features: [],
  flags: [],
});
const me = identity(Object.values(permissions));

const context: Record<string, Handler> = {
  'GET /organization/context': () => [
    200,
    {
      companies: [{ id: 'c-1', legalName: 'Empresa', baseCurrency: 'COP', isActive: true }],
      branches: [{ id: 'b-1', companyId: 'c-1', code: 'BOG', name: 'Bogotá', timeZone: 'America/Bogota', isActive: true }],
      warehouses: [
        { id: 'w-a', branchId: 'b-1', code: 'A1', name: 'Principal', type: 'normal', isActive: true },
        { id: 'w-q', branchId: 'b-1', code: 'CU', name: 'Cuarentena', type: 'normal', isActive: true },
        { id: 'w-t', branchId: 'b-1', code: 'TR', name: 'Tránsito', type: 'transit', isActive: true },
      ],
    },
  ],
};

interface LineSeed {
  id: string;
  description: string;
  quantity: string;
  /** Si la línea mueve mercancía; un servicio no tiene almacén. */
  warehouseId?: string | null;
  quantityBase?: string;
  unit?: string;
  disposition?: string | null;
}

/** Documento emitido como lo devuelve la Api, con solo lo que estas pantallas leen. */
function document(id: string, type: string, number: string, lines: LineSeed[], extra: Partial<SalesDocument> = {}): SalesDocument {
  return {
    header: {
      id, type, status: 'issued', companyId: 'c-1', branchId: 'b-1', partyId: 'pa-1', number, documentDate: '2026-12-10',
      issuedAt: '2026-12-10T15:00:00Z', currency: 'COP', baseCurrency: 'COP', exchangeRate: '1', referenceCurrency: null, referenceRate: null,
      referenceRateFixed: false, subtotal: '0', discountTotal: '0', netTotal: '0', taxTotal: '0', withholdingTotal: '0', roundingAdjustment: '0',
      total: '0', payableTotal: '0', baseTotal: '0', referenceTotal: null, rowVersion: 7,
    },
    notes: null, statusReason: null, paymentKind: 'cash', creditDays: 0, installmentCount: 0, intervalDays: 0, salespersonId: null,
    priceListId: null, globalDiscountPercent: '0', validUntil: null, taxes: [], installments: [], approvals: [], pending: null,
    lines: lines.map((l, index) => ({
      id: l.id, lineNumber: index + 1, productId: `p-${l.id}`, variantId: null, description: l.description, quantity: l.quantity,
      unit: l.unit ?? 'unit', quantityBase: l.quantityBase ?? l.quantity, unitPrice: '1000', referenceUnitPrice: null, priceIncludesTax: false,
      isManualPrice: false, discountPercent: '0', discountAmount: '0', gross: '0', discount: '0', net: '0', tax: '0', total: '1000',
      sourceLineId: null, warehouseId: l.warehouseId === undefined ? 'w-a' : l.warehouseId, isKit: false, disposition: l.disposition ?? null,
      returnWarehouseId: null,
    })),
    ...extra,
  } as unknown as SalesDocument;
}

/** Factura de 6 cajas de leche (de 12 unidades cada una, así que lo pendiente llega en unidades) y un servicio de instalación. */
const invoice = document('f-1', 'sales.invoice', 'FAC-1', [
  { id: 'fl-1', description: 'Leche en caja', quantity: '6', quantityBase: '72', unit: 'box' },
  { id: 'fl-2', description: 'Instalación', quantity: '1', warehouseId: null },
]);

const listOf = (doc: SalesDocument): Handler => () => [200, { items: [doc.header], nextCursor: null }];

async function openInvoice(user: ReturnType<typeof userEvent.setup>) {
  await user.click(await screen.findByRole('button', { name: 'Ver FAC-1' }));
  return screen.findByRole('dialog');
}

describe('Transmisión fiscal en el detalle', () => {
  const transmission = {
    id: 's-1', documentId: 'f-1', companyId: 'c-1', branchId: 'b-1', documentType: 'sales.invoice', number: 'FAC-1', issuedAt: '2026-12-01T15:00:00Z',
    status: 'rejected', inContingency: false, provider: 'simulated', providerName: 'Simulador', environment: 'simulated', simulated: true,
    messages: ['SIM-01: no existe.'], errorCode: null, errorText: null, canResend: true,
  };
  const routes: Record<string, Handler> = { ...context, 'GET /sales/invoices': listOf(invoice), 'GET /sales/invoices/f-1': () => [200, invoice] };

  it('muestra el estado, el motivo y la marca de simulado a quien puede verla', async () => {
    const calls = mockApi({ ...me, permissions: [...me.permissions, 'localization.fiscal_document.read'] }, {
      ...routes,
      'GET /localization/fiscal/documents': () => [200, { items: [transmission], nextCursor: null }],
    });
    renderApp('/sales/invoices');
    const dialog = within(await openInvoice(userEvent.setup()));

    expect(await dialog.findByText('Rechazado')).toBeVisible();
    expect(dialog.getByText('SIM-01: no existe.')).toBeVisible();
    expect(dialog.getByText('SIMULADO, SIN VALIDEZ FISCAL')).toBeVisible();
    expect(dialog.getByRole('link', { name: 'Ver en la bandeja' })).toHaveAttribute('href', '/fiscal/documents?number=FAC-1');
    expect(calls.some((c) => c.includes('documentId=f-1'))).toBe(true);
  });

  it('ni siquiera la pide sin el permiso', async () => {
    const calls = mockApi(me, routes);
    renderApp('/sales/invoices');
    await openInvoice(userEvent.setup());

    expect(await screen.findByText('Leche en caja')).toBeVisible();
    expect(calls.some((c) => c.includes('/localization/'))).toBe(false);
  });
});

describe('Cobrar una factura pendiente', () => {
  const other = document('f-2', 'sales.invoice', 'FAC-2', []);
  const draft = document('f-3', 'sales.invoice', 'FAC-3', []);
  const debt = { id: 'i-1', nature: 'charge', sourceId: 'f-1', number: 'FAC-1', balance: '60000', currency: 'COP' };
  const routes: Record<string, Handler> = {
    ...context,
    'GET /sales/invoices': () => [200, { items: [invoice.header, other.header, { ...draft.header, status: 'draft', number: null }], nextCursor: null }],
    'GET /sales/invoices/f-1': () => [200, invoice],
    'GET /receivables/receivable/items': () => [200, { items: [debt], nextCursor: null }],
  };
  const withCash = (...granted: string[]) => ({ ...me, permissions: [...me.permissions, ...granted] });

  it('ofrece cobrar solo las que tienen saldo, en la lista y en el detalle, con una consulta por página', async () => {
    const calls = mockApi(withCash('receivables.receivable.read', 'receivables.receipt.create'), routes);
    renderApp('/sales/invoices');

    const link = await screen.findByRole('link', { name: 'Cobrar FAC-1' });
    expect(link).toHaveAttribute('href', '/receivables/receipts/new?item=i-1');
    expect(screen.queryByRole('link', { name: 'Cobrar FAC-2' })).toBeNull();
    const asked = calls.filter((c) => c.startsWith('GET /receivables/receivable/items?'));
    expect(asked).toHaveLength(1);
    expect(asked[0]).toContain('documentId=f-1&documentId=f-2');
    expect(asked[0]).not.toContain('f-3');

    const dialog = within(await openInvoice(userEvent.setup()));
    expect(await dialog.findByText(/Por cobrar:.*60\.000/)).toBeVisible();
    expect(dialog.getByRole('link', { name: 'Cobrar FAC-1' })).toBeVisible();
  });

  it('quien no cobra ve lo que se debe, pero no el botón', async () => {
    mockApi(withCash('receivables.receivable.read'), routes);
    renderApp('/sales/invoices');
    const dialog = within(await openInvoice(userEvent.setup()));
    expect(await dialog.findByText(/Por cobrar:/)).toBeVisible();
    expect(screen.queryByRole('link', { name: /Cobrar/ })).toBeNull();
  });

  it('sin permiso de ver la cartera no pregunta nada', async () => {
    const calls = mockApi(withCash('receivables.receipt.create'), routes);
    renderApp('/sales/invoices');
    await openInvoice(userEvent.setup());
    expect(await screen.findByText('Leche en caja')).toBeVisible();
    expect(calls.some((c) => c.includes('/receivables/'))).toBe(false);
  });
});

describe('Nota crédito', () => {
  it('devuelve una parte de una línea en su unidad, con lo que pasa con la mercancía y el servicio sin mercancía', async () => {
    let sent: unknown = null;
    mockApi(me, {
      ...context,
      'GET /sales/invoices': listOf(invoice),
      'GET /sales/invoices/f-1': () => [200, invoice],
      // Ya se devolvieron 2 de las 6 cajas (24 unidades base): quedan 4.
      'GET /sales/invoices/f-1/returnable': () => [
        200,
        [
          { lineId: 'fl-1', lineNumber: 1, quantity: '72', linked: '24', pending: '48' },
          { lineId: 'fl-2', lineNumber: 2, quantity: '1', linked: '0', pending: '1' },
        ],
      ],
      'POST /sales/credit-notes/from-invoice': ({ body, key }) => {
        sent = { body, key: Boolean(key) };
        return [201, document('nc-1', 'sales.credit_note', 'NC-1', [])];
      },
    });
    const user = userEvent.setup();
    renderApp('/sales/invoices');

    const dialog = await openInvoice(user);
    await user.click(within(dialog).getByRole('button', { name: 'Nota crédito' }));
    expect(await within(dialog).findByRole('cell', { name: '4 box' })).toBeVisible();
    expect(within(dialog).getByRole('heading', { name: 'Nota crédito' })).toBeVisible();
    // Un servicio solo puede ir «sin mercancía».
    const service = within(dialog).getByLabelText('Qué pasa con la mercancía de Instalación');
    expect(within(service).getAllByRole('option').map((o) => o.textContent)).toEqual(['Sin mercancía']);

    await user.type(within(dialog).getByLabelText('Motivo'), 'Cliente devolvió cajas golpeadas');
    await user.type(within(dialog).getByLabelText('Cantidad a devolver de Leche en caja'), '1,5');
    await user.selectOptions(within(dialog).getByLabelText('Qué pasa con la mercancía de Leche en caja'), 'quarantine');
    // El almacén de destino se elige solo si se quiere uno distinto del de cuarentena de la sucursal; el de tránsito no se ofrece.
    const warehouse = within(dialog).getByLabelText('Almacén de Leche en caja');
    expect(within(warehouse).queryByRole('option', { name: 'TR · Tránsito' })).not.toBeInTheDocument();
    await user.selectOptions(warehouse, 'w-q');
    await user.click(within(dialog).getByRole('button', { name: 'Emitir' }));

    await waitFor(() =>
      expect(sent).toEqual({
        key: true,
        body: {
          invoiceId: 'f-1',
          reason: 'Cliente devolvió cajas golpeadas',
          lines: [{ invoiceLineId: 'fl-1', quantity: '1.5', disposition: 'quarantine', warehouseId: 'w-q' }],
          issue: true,
        },
      }),
    );
    await waitFor(() => expect(toasts()).toContain('Nota crédito NC-1 emitida'));
  });

  it('«devolver todo lo pendiente» llena cada línea con lo que falta y deja el almacén de salida', async () => {
    let sent: { lines: unknown[] } | null = null;
    mockApi(me, {
      ...context,
      'GET /sales/invoices': listOf(invoice),
      'GET /sales/invoices/f-1': () => [200, invoice],
      'GET /sales/invoices/f-1/returnable': () => [
        200,
        [
          { lineId: 'fl-1', lineNumber: 1, quantity: '72', linked: '0', pending: '72' },
          { lineId: 'fl-2', lineNumber: 2, quantity: '1', linked: '0', pending: '1' },
        ],
      ],
      'POST /sales/credit-notes/from-invoice': ({ body }) => {
        sent = body as { lines: unknown[] };
        return [201, document('nc-1', 'sales.credit_note', 'NC-1', [])];
      },
    });
    const user = userEvent.setup();
    renderApp('/sales/invoices');

    const dialog = await openInvoice(user);
    await user.click(within(dialog).getByRole('button', { name: 'Nota crédito' }));
    await user.click(await within(dialog).findByRole('button', { name: 'Devolver todo lo pendiente' }));
    expect(within(dialog).getByLabelText('Cantidad a devolver de Leche en caja')).toHaveValue('6');
    await user.type(within(dialog).getByLabelText('Motivo'), 'Anulación comercial');
    await user.click(within(dialog).getByRole('button', { name: 'Emitir' }));

    await waitFor(() =>
      expect(sent?.lines).toEqual([
        { invoiceLineId: 'fl-1', quantity: '6', disposition: 'restock', warehouseId: null },
        { invoiceLineId: 'fl-2', quantity: '1', disposition: 'none', warehouseId: null },
      ]),
    );
  });

  it('si otra nota se emitió antes y la cantidad ya supera lo pendiente, muestra el error sin cerrar el formulario', async () => {
    mockApi(me, {
      ...context,
      'GET /sales/invoices': listOf(invoice),
      'GET /sales/invoices/f-1': () => [200, invoice],
      'GET /sales/invoices/f-1/returnable': () => [200, [{ lineId: 'fl-1', lineNumber: 1, quantity: '72', linked: '0', pending: '72' }]],
      'POST /sales/credit-notes/from-invoice': () => problem(409, 'documents.link.exceeds_pending'),
    });
    const user = userEvent.setup();
    renderApp('/sales/invoices');

    const dialog = await openInvoice(user);
    await user.click(within(dialog).getByRole('button', { name: 'Nota crédito' }));
    await user.type(await within(dialog).findByLabelText('Motivo'), 'Devolución');
    await user.type(within(dialog).getByLabelText('Cantidad a devolver de Leche en caja'), '6');
    await user.click(within(dialog).getByRole('button', { name: 'Emitir' }));

    expect(await within(dialog).findByText('La cantidad supera lo pendiente del documento de origen.', {}, slow)).toBeVisible();
    expect(within(dialog).getByLabelText('Cantidad a devolver de Leche en caja')).toHaveValue('6');
  });

  it('marca la cantidad que pasa de lo pendiente y no deja guardar sin motivo', async () => {
    mockApi(me, {
      ...context,
      'GET /sales/invoices': listOf(invoice),
      'GET /sales/invoices/f-1': () => [200, invoice],
      'GET /sales/invoices/f-1/returnable': () => [200, [{ lineId: 'fl-1', lineNumber: 1, quantity: '72', linked: '48', pending: '24' }]],
    });
    const user = userEvent.setup();
    renderApp('/sales/invoices');

    const dialog = await openInvoice(user);
    await user.click(within(dialog).getByRole('button', { name: 'Nota crédito' }));
    const quantity = await within(dialog).findByLabelText('Cantidad a devolver de Leche en caja');
    await user.type(quantity, '3');
    expect(quantity).toHaveAttribute('aria-invalid', 'true');
    expect(within(dialog).getByRole('button', { name: 'Emitir' })).toBeDisabled();
  });

  it('con todo ya devuelto lo dice en lugar de mostrar un formulario vacío', async () => {
    mockApi(me, {
      ...context,
      'GET /sales/invoices': listOf(invoice),
      'GET /sales/invoices/f-1': () => [200, invoice],
      'GET /sales/invoices/f-1/returnable': () => [200, [{ lineId: 'fl-1', lineNumber: 1, quantity: '72', linked: '72', pending: '0' }]],
    });
    const user = userEvent.setup();
    renderApp('/sales/invoices');

    const dialog = await openInvoice(user);
    await user.click(within(dialog).getByRole('button', { name: 'Nota crédito' }));
    expect(await within(dialog).findByText(/Ya se devolvió todo lo facturado/)).toBeVisible();
  });
});

describe('Nota débito', () => {
  it('cobra un valor adicional por unidad en una línea y un cargo aparte', async () => {
    let sent: unknown = null;
    mockApi(me, {
      ...context,
      'GET /sales/invoices': listOf(invoice),
      'GET /sales/invoices/f-1': () => [200, invoice],
      'GET /catalog/tax-categories': () => [200, { items: [{ key: 'general', name: 'General' }] }],
      'POST /sales/debit-notes/from-invoice': ({ body }) => {
        sent = body;
        return [201, document('nd-1', 'sales.debit_note', 'ND-1', [])];
      },
    });
    const user = userEvent.setup();
    renderApp('/sales/invoices');

    const dialog = await openInvoice(user);
    await user.click(within(dialog).getByRole('button', { name: 'Nota débito' }));
    await user.type(within(dialog).getByLabelText('Motivo'), 'Ajuste de precio y flete');
    const quantity = within(dialog).getByLabelText('Cantidad a ajustar de Leche en caja');
    expect(quantity).toHaveValue('6');
    await user.clear(quantity);
    await user.type(quantity, '4');
    await user.type(within(dialog).getByLabelText('Valor adicional por unidad de Leche en caja'), '250');
    await user.click(within(dialog).getByRole('button', { name: 'Agregar cargo' }));
    await user.type(within(dialog).getByLabelText('Descripción del cargo 1'), 'Flete');
    await user.type(within(dialog).getByLabelText('Valor unitario del cargo 1'), '15000');
    await user.selectOptions(await within(dialog).findByRole('combobox', { name: 'Impuesto del cargo 1' }), 'General');
    await user.click(within(dialog).getByRole('button', { name: 'Emitir' }));

    await waitFor(() =>
      expect(sent).toEqual({
        invoiceId: 'f-1',
        reason: 'Ajuste de precio y flete',
        lines: [
          { invoiceLineId: 'fl-1', description: null, quantity: '4', unitPrice: '250' },
          { invoiceLineId: null, description: 'Flete', quantity: '1', unitPrice: '15000', taxCategory: 'general' },
        ],
        issue: true,
      }),
    );
    await waitFor(() => expect(toasts()).toContain('Nota débito ND-1 emitida'));
  });

  it('sin ningún valor adicional ni cargo no deja guardar', async () => {
    mockApi(me, { ...context, 'GET /sales/invoices': listOf(invoice), 'GET /sales/invoices/f-1': () => [200, invoice] });
    const user = userEvent.setup();
    renderApp('/sales/invoices');

    const dialog = await openInvoice(user);
    await user.click(within(dialog).getByRole('button', { name: 'Nota débito' }));
    await user.type(within(dialog).getByLabelText('Motivo'), 'Nada');
    expect(within(dialog).getByRole('button', { name: 'Emitir' })).toBeDisabled();
  });
});

describe('Devolución de clientes', () => {
  const note = document(
    'nc-1',
    'sales.credit_note',
    'NC-1',
    [
      { id: 'nl-1', description: 'Leche en caja', quantity: '2', quantityBase: '24', unit: 'box', disposition: 'restock' },
      { id: 'nl-2', description: 'Yogur', quantity: '3', disposition: 'scrap' },
    ],
    { correction: { invoiceId: 'f-1', reason: 'Cajas golpeadas', invoiceNumber: 'FV-1' } },
  );

  it('la lista de notas crédito muestra el motivo y lo que pasa con la mercancía, y recibe lo que falta', async () => {
    let sent: unknown = null;
    mockApi(me, {
      ...context,
      'GET /sales/credit-notes': listOf(note),
      'GET /sales/credit-notes/nc-1': () => [200, note],
      // Del yogur ya se recibió 1 de 3.
      'GET /sales/credit-notes/nc-1/receivable': () => [
        200,
        [
          { lineId: 'nl-1', lineNumber: 1, quantity: '24', linked: '0', pending: '24' },
          { lineId: 'nl-2', lineNumber: 2, quantity: '3', linked: '1', pending: '2' },
        ],
      ],
      'POST /sales/returns/from-credit-note': ({ body }) => {
        sent = body;
        return [201, document('dv-1', 'sales.return', 'DEV-1', [])];
      },
    });
    const user = userEvent.setup();
    renderApp('/sales/credit-notes');

    expect(await screen.findByRole('heading', { name: 'Notas crédito' })).toBeVisible();
    await user.click(await screen.findByRole('button', { name: 'Ver NC-1' }));
    const dialog = await screen.findByRole('dialog');
    expect(await within(dialog).findByText('Motivo: Cajas golpeadas')).toBeVisible();
    expect(within(dialog).getByText('Corrige la factura FV-1')).toBeVisible();
    expect(within(dialog).getByRole('cell', { name: 'Vuelve a existencias' })).toBeVisible();
    expect(within(dialog).getByRole('cell', { name: 'Merma' })).toBeVisible();

    await user.click(within(dialog).getByRole('button', { name: 'Recibir devolución' }));
    expect(await within(dialog).findByLabelText('Cantidad recibida de Leche en caja')).toHaveValue('2');
    expect(within(dialog).getByRole('heading', { name: 'Recibir devolución' })).toBeVisible();
    const yogurt = within(dialog).getByLabelText('Cantidad recibida de Yogur');
    expect(yogurt).toHaveValue('2');
    await user.clear(yogurt);
    await user.click(within(dialog).getByRole('button', { name: 'Recibir' }));

    await waitFor(() =>
      expect(sent).toEqual({ creditNoteId: 'nc-1', lines: [{ creditNoteLineId: 'nl-1', quantity: '2' }], issue: true }),
    );
    await waitFor(() => expect(toasts()).toContain('Devolución DEV-1 recibida'));
  });

  it('una nota crédito solo de servicios no ofrece recibir devolución', async () => {
    const services = document('nc-2', 'sales.credit_note', 'NC-2', [
      { id: 'nl-1', description: 'Instalación', quantity: '1', warehouseId: null, disposition: 'none' },
    ]);
    mockApi(me, { ...context, 'GET /sales/credit-notes': listOf(services), 'GET /sales/credit-notes/nc-2': () => [200, services] });
    const user = userEvent.setup();
    renderApp('/sales/credit-notes');

    await user.click(await screen.findByRole('button', { name: 'Ver NC-2' }));
    const dialog = await screen.findByRole('dialog');
    expect(await within(dialog).findByRole('button', { name: 'Anular' })).toBeVisible();
    expect(within(dialog).queryByRole('button', { name: 'Recibir devolución' })).not.toBeInTheDocument();
  });

  it('la lista de devoluciones abre el detalle sin forma de pago ni anulación', async () => {
    const received = document('dv-1', 'sales.return', 'DEV-1', [{ id: 'rl-1', description: 'Leche en caja', quantity: '2' }]);
    mockApi(me, { ...context, 'GET /sales/returns': listOf(received), 'GET /sales/returns/dv-1': () => [200, received] });
    const user = userEvent.setup();
    renderApp('/sales/returns');

    expect(await screen.findByRole('heading', { name: 'Devoluciones de clientes' })).toBeVisible();
    await user.click(await screen.findByRole('button', { name: 'Ver DEV-1' }));
    const dialog = await screen.findByRole('dialog');
    expect(await within(dialog).findByRole('heading', { name: 'Devolución' })).toBeVisible();
    expect(within(dialog).queryByText(/Contado/)).not.toBeInTheDocument();
    expect(within(dialog).queryByRole('button', { name: 'Anular' })).not.toBeInTheDocument();
  });
});

describe('Anulación', () => {
  it('anula una factura emitida con motivo', async () => {
    let sent: unknown = null;
    mockApi(me, {
      ...context,
      'GET /sales/invoices': listOf(invoice),
      'GET /sales/invoices/f-1': () => [200, invoice],
      'POST /sales/invoices/f-1/void': ({ body }) => {
        sent = body;
        return [200, { ...invoice, header: { ...invoice.header, status: 'voided' } }];
      },
    });
    const user = userEvent.setup();
    renderApp('/sales/invoices');

    const dialog = await openInvoice(user);
    await user.click(within(dialog).getByRole('button', { name: 'Anular' }));
    expect(within(dialog).getByText(/No se puede anular si ya se transmitió/)).toBeVisible();
    await user.type(within(dialog).getByLabelText('Motivo de la anulación'), 'Error de digitación');
    await user.click(within(dialog).getByRole('button', { name: 'Anular' }));

    await waitFor(() => expect(sent).toEqual({ reason: 'Error de digitación', rowVersion: 7 }));
    await waitFor(() => expect(toasts()).toContain('Documento anulado'));
  });

  it('con pagos aplicados explica que hay que desaplicarlos primero', async () => {
    mockApi(me, {
      ...context,
      'GET /sales/invoices': listOf(invoice),
      'GET /sales/invoices/f-1': () => [200, invoice],
      'POST /sales/invoices/f-1/void': () => problem(409, 'sales.invoice.has_payments', { applied: '50000', currency: 'COP', payments: 1 }),
    });
    const user = userEvent.setup();
    renderApp('/sales/invoices');

    const dialog = await openInvoice(user);
    await user.click(within(dialog).getByRole('button', { name: 'Anular' }));
    await user.type(within(dialog).getByLabelText('Motivo de la anulación'), 'Error');
    await user.click(within(dialog).getByRole('button', { name: 'Anular' }));

    expect(await within(dialog).findByText(/desaplícalos primero/, {}, slow)).toBeVisible();
  });

  it('ya transmitida, indica que se corrige con una nota crédito', async () => {
    mockApi(me, {
      ...context,
      'GET /sales/invoices': listOf(invoice),
      'GET /sales/invoices/f-1': () => [200, invoice],
      'POST /sales/invoices/f-1/void': () => problem(409, 'sales.invoice.credit_note_required', { fiscalStatus: 'accepted' }),
    });
    const user = userEvent.setup();
    renderApp('/sales/invoices');

    const dialog = await openInvoice(user);
    await user.click(within(dialog).getByRole('button', { name: 'Anular' }));
    await user.type(within(dialog).getByLabelText('Motivo de la anulación'), 'Error');
    await user.click(within(dialog).getByRole('button', { name: 'Anular' }));

    expect(await within(dialog).findByText(/corrígelo con una nota crédito/, {}, slow)).toBeVisible();
  });

  it('una factura anulada muestra el motivo y ya no ofrece correcciones', async () => {
    const voided = { ...invoice, statusReason: 'Error de digitación', header: { ...invoice.header, status: 'voided' } } as SalesDocument;
    mockApi(me, { ...context, 'GET /sales/invoices': listOf(voided), 'GET /sales/invoices/f-1': () => [200, voided] });
    const user = userEvent.setup();
    renderApp('/sales/invoices');

    const dialog = await openInvoice(user);
    expect(await within(dialog).findByText('Anulado: Error de digitación')).toBeVisible();
    for (const name of ['Anular', 'Nota crédito', 'Nota débito']) expect(within(dialog).queryByRole('button', { name })).not.toBeInTheDocument();
  });

  it('quien vende sin permisos de corrección no ve notas ni anulación', async () => {
    mockApi(identity([permissions.invoiceRead, permissions.invoiceCreate, permissions.creditNoteRead]), {
      ...context,
      'GET /sales/invoices': listOf(invoice),
      'GET /sales/invoices/f-1': () => [200, invoice],
    });
    const user = userEvent.setup();
    renderApp('/sales/invoices');

    const dialog = await openInvoice(user);
    expect(await within(dialog).findByRole('cell', { name: 'Leche en caja' })).toBeVisible();
    for (const name of ['Anular', 'Nota crédito', 'Nota débito']) expect(within(dialog).queryByRole('button', { name })).not.toBeInTheDocument();
  });

  it('sin permiso de lectura, la lista de notas débito no se abre', async () => {
    mockApi(identity([permissions.invoiceRead]), { ...context });
    renderApp('/sales/debit-notes');
    expect(await screen.findByRole('alert')).toHaveTextContent('No tienes acceso a esta pantalla');

    expect(screen.queryByRole('heading', { name: 'Notas débito' })).not.toBeInTheDocument();
  });
});
