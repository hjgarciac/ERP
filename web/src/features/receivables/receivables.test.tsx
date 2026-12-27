import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { subtractDecimals, sumDecimals } from './amounts';
import { permissions, type OpenItem } from './api';
import { parseAccounts, previousMonth } from './helpers';
import type { CurrentIdentity } from '@/shared/auth/me';
import { mockApi, problem, renderApp, type Handler } from '@/test/app';
import { toastStore } from '@/shared/ui/toast-store';

const toasts = () => toastStore.get().map((x) => x.title);

const me: CurrentIdentity = {
  userId: 'sub-1',
  tenantId: 't-1',
  username: 'caja@example.com',
  email: 'caja@example.com',
  displayName: 'Caja',
  language: 'es-CO',
  timeZone: 'America/Bogota',
  permissions: [...Object.values(permissions), 'currencies.rates.read'],
  modules: ['receivables'],
  features: [],
  flags: [],
};

const item = (over: Partial<OpenItem>): OpenItem => ({
  id: 'i-1', side: 'receivable', nature: 'charge', companyId: 'c-1', branchId: 'b-1', partyId: 'p-1', sourceType: 'sales.invoice', sourceId: 'd-1',
  number: 'FAC-1', documentDate: '2020-01-01', dueDate: '2020-01-31', currency: 'COP', amount: '100000.0000', applied: '40000.0000',
  balance: '60000.0000', baseCurrency: 'COP', baseAmount: '100000', baseApplied: '40000', indexed: false, documentCurrency: null, cancelled: false,
  partyName: 'Tienda La 14', ...over,
});
const advance = item({
  id: 'i-9', nature: 'credit', sourceType: 'receivables.receipt', number: 'RC-9', amount: '30000', applied: '0', balance: '30000',
});

const base: Record<string, Handler> = {
  'GET /organization/context': () => [
    200,
    {
      companies: [{ id: 'c-1', legalName: 'Empresa', baseCurrency: 'COP', isActive: true }],
      branches: [{ id: 'b-1', companyId: 'c-1', code: 'BOG', name: 'Bogotá', timeZone: 'America/Bogota', isActive: true }],
      warehouses: [],
    },
  ],
  'GET /parties': () => [200, { items: [{ id: 'p-1', displayName: 'Tienda La 14', idNumber: '900500' }], nextCursor: null }],
  'GET /currencies/rate-types': () => [200, { items: [], sources: [], currencies: ['COP', 'USD'] }],
  'GET /receivables/receivable/items': () => [200, { items: [item({}), item({ id: 'i-2', number: 'FAC-2', dueDate: '2999-01-31', balance: '20000' }), advance], nextCursor: null }],
};

const emptyPage: Handler = () => [200, { items: [], nextCursor: null }];

describe('Cuentas por cobrar', () => {
  it('lista los saldos con lo vencido marcado y los abonos en negativo; quitando el filtro, también lo saldado', async () => {
    const calls = mockApi(me, base);
    const user = userEvent.setup();
    renderApp('/receivables/receivable');

    const overdue = (await screen.findByText('FAC-1')).closest('tr')!;
    expect(within(overdue).getByText('Vencida')).toBeVisible();
    expect(within(overdue).getByText('Tienda La 14')).toBeVisible();
    expect(within(overdue).getByText(/60\.000/)).toBeVisible();
    expect(within(screen.getByText('FAC-2').closest('tr')!).queryByText('Vencida')).toBeNull();
    expect(within(screen.getByText('RC-9').closest('tr')!).getAllByText(/-.*30\.000/)).toHaveLength(2);

    const lists = () => calls.filter((c) => c.startsWith('GET /receivables/receivable/items?'));
    expect(lists().every((c) => c.includes('open=true'))).toBe(true);
    await user.selectOptions(screen.getByLabelText('Saldo'), 'Todos');
    await waitFor(() => expect(lists().at(-1)).toContain('open=false'));
  });

  it('muestra la antigüedad con totales por moneda, sin mezclar monedas', async () => {
    const row = { partyId: 'p-1', partyName: 'Tienda La 14', currency: 'COP', current: '0', days1To30: '0.1', days31To60: '0', days61To90: '0', over90: '100', credits: '30', total: '70.1' };
    const calls = mockApi(me, {
      ...base,
      'GET /receivables/receivable/aging': () => [
        200,
        [row, { ...row, partyId: 'p-2', partyName: 'Otro', days1To30: '0.2', credits: '0', total: '100.2' }, { ...row, partyId: 'p-2', partyName: 'Otro', currency: 'USD', total: '5' }],
      ],
    });
    const user = userEvent.setup();
    renderApp('/receivables/receivable');
    await user.click(await screen.findByRole('tab', { name: 'Antigüedad' }));

    const total = (await screen.findByRole('rowheader', { name: 'Total COP' })).closest('tr')!;
    expect(within(total).getByText(/170,3/)).toBeVisible();
    expect(screen.getByRole('rowheader', { name: 'Total USD' })).toBeVisible();
    expect(calls.some((c) => c.startsWith('GET /receivables/receivable/aging?asOf=') && c.includes('companyId=c-1'))).toBe(true);
  });

  it('desaplica un pago con su motivo; lo automático no se puede desaplicar', async () => {
    const allocation = {
      id: 'a-1', chargeItemId: 'i-1', creditItemId: 'i-9', otherNumber: 'RC-1', otherSourceType: 'receivables.receipt', paymentId: 'r-1', appliedOn: '2026-12-01',
      chargeAmount: '40000', creditAmount: '40000', chargeBase: '40000', creditBase: '41000', fxDifference: '1000', automatic: false, reversedOn: null, reversalReason: null,
    };
    const sent: unknown[] = [];
    mockApi(me, {
      ...base,
      'GET /receivables/receivable/items/i-1': () => [
        200,
        { item: item({}), installments: [], allocations: [allocation, { ...allocation, id: 'a-2', otherNumber: 'NC-1', otherSourceType: 'sales.credit_note', automatic: true }] },
      ],
      'POST /receivables/receivable/allocations/a-1/reverse': ({ body, key }) => {
        sent.push([body, key !== null]);
        return [200, 'a-3'];
      },
    });
    const user = userEvent.setup();
    renderApp('/receivables/receivable');
    await user.click(await screen.findByRole('button', { name: 'FAC-1' }));

    expect(await screen.findByText('Automática')).toBeVisible();
    expect(screen.queryByRole('button', { name: 'Desaplicar NC-1' })).toBeNull();
    await user.click(screen.getByRole('button', { name: 'Desaplicar RC-1' }));
    await user.type(screen.getByLabelText('Motivo (opcional)'), 'Factura equivocada');
    await user.click(screen.getByRole('button', { name: 'Confirmar desaplicación' }));

    await waitFor(() => expect(toasts()).toContain('Aplicación deshecha.'));
    expect(sent).toEqual([[{ reason: 'Factura equivocada', date: null }, true]]);
  });

  it('aplica un anticipo a la factura elegida', async () => {
    const sent: unknown[] = [];
    mockApi(me, {
      ...base,
      'GET /receivables/receivable/items/i-9': () => [200, { item: advance, installments: [], allocations: [] }],
      'POST /receivables/receivable/items/i-9/apply': ({ body }) => {
        sent.push(body);
        return [200, ['a-1']];
      },
    });
    const user = userEvent.setup();
    renderApp('/receivables/receivable');
    await user.click(await screen.findByRole('button', { name: 'RC-9' }));
    const dialog = await screen.findByRole('dialog');
    await user.click(await within(dialog).findByRole('checkbox', { name: 'FAC-1' }));
    await user.click(within(dialog).getByRole('button', { name: 'Aplicar' }));
    await waitFor(() => expect(sent).toEqual([{ applications: [{ itemId: 'i-1', amount: null, creditAmount: null }], date: null }]));
  });

  it('sin permiso de aplicar no ofrece desaplicar ni registrar', async () => {
    mockApi({ ...me, permissions: [permissions.receivableRead] }, base);
    renderApp('/receivables/receivable');
    expect(await screen.findByText('FAC-1')).toBeVisible();
    expect(screen.queryByRole('link', { name: 'Nuevo recibo de caja' })).toBeNull();
  });
});

describe('Recibo de caja', () => {
  it('registra varios medios y monedas, y lo aplica a las facturas marcadas', async () => {
    const sent: { body: unknown; key: boolean }[] = [];
    mockApi(me, {
      ...base,
      'GET /receivables/receipts': emptyPage,
      'POST /receivables/receipts': ({ body, key }) => {
        sent.push({ body, key: key !== null });
        return [201, { payment: { number: 'RC-5', amount: '461000', currency: 'COP' } }];
      },
    });
    const user = userEvent.setup();
    const router = renderApp('/receivables/receipts/new');

    await user.selectOptions(await screen.findByLabelText('Cliente'), await screen.findByRole('option', { name: 'Tienda La 14 · 900500' }));
    const save = screen.getByRole('button', { name: 'Registrar recibo' });
    expect(save).toBeDisabled();
    const first = screen.getByRole('group', { name: 'Medio de pago 1' });
    await user.type(within(first).getByLabelText('Valor'), '51000,50');

    // El anticipo no aparece: solo se cancelan cargos.
    const invoice = await screen.findByRole('checkbox', { name: 'FAC-1' });
    expect(screen.queryByRole('checkbox', { name: 'RC-9' })).toBeNull();
    await user.click(invoice);
    await user.type(screen.getByLabelText('Abono a FAC-1'), '70000');
    expect(screen.getByText('Supera el saldo.')).toBeVisible();
    expect(save).toBeDisabled();
    await user.clear(screen.getByLabelText('Abono a FAC-1'));
    await user.type(screen.getByLabelText('Abono a FAC-1'), '50000,25');
    expect(screen.getByText('Queda a favor').nextElementSibling).toHaveTextContent('1.000,25');

    await user.click(screen.getByRole('button', { name: 'Agregar medio de pago' }));
    const second = screen.getByRole('group', { name: 'Medio de pago 2' });
    await user.type(within(second).getByLabelText('Valor'), '100');
    await user.selectOptions(within(second).getByLabelText('Moneda'), 'USD');
    await user.type(within(second).getByLabelText('Tasa pactada'), '4100');
    await user.type(within(second).getByLabelText('Referencia'), 'TRX-1');
    expect(screen.queryByText('Queda a favor')).toBeNull();

    await user.click(save);
    await waitFor(() => expect(router.state.location.pathname).toBe('/receivables/receipts'));
    expect(toasts()).toContain('Recibo RC-5 registrado.');
    expect(sent).toHaveLength(1);
    expect(sent[0]).toMatchObject({
      key: true,
      body: {
        branchId: 'b-1',
        partyId: 'p-1',
        currency: 'COP',
        lines: [
          { method: 'cash', amount: '51000.50', currency: 'COP', rate: null, reference: null },
          { method: 'transfer', amount: '100', currency: 'USD', rate: '4100', reference: 'TRX-1' },
        ],
        applications: [{ itemId: 'i-1', amount: '50000.25', creditAmount: null }],
        notes: null,
      },
    });
  });

  describe('abierto desde una factura', () => {
    const detail = (over: Partial<OpenItem> = {}): Handler => () => [200, { item: item(over), installments: [], allocations: [] }];

    it('viene con el cliente, el saldo y la factura marcada: solo falta registrarlo', async () => {
      const sent: unknown[] = [];
      mockApi(me, {
        ...base,
        'GET /receivables/receivable/items/i-1': detail({ balance: '60000.5000' }),
        'GET /receivables/receivable/items': () => [200, { items: [item({ balance: '60000.5000' }), item({ id: 'i-2', number: 'FAC-2' })], nextCursor: null }],
        'GET /receivables/receipts': emptyPage,
        'POST /receivables/receipts': ({ body }) => {
          sent.push(body);
          return [201, { payment: { number: 'RC-5', amount: '60000.5', currency: 'COP' } }];
        },
      });
      const user = userEvent.setup();
      const router = renderApp('/receivables/receipts/new?item=i-1');

      expect(await screen.findByLabelText('Valor')).toHaveValue('60000,5');
      expect(screen.getByLabelText('Cliente')).toHaveValue('p-1');
      expect(await screen.findByRole('checkbox', { name: 'FAC-1' })).toBeChecked();
      expect(screen.getByRole('checkbox', { name: 'FAC-2' })).not.toBeChecked();
      await user.click(screen.getByRole('button', { name: 'Registrar recibo' }));

      await waitFor(() => expect(router.state.location.pathname).toBe('/receivables/receipts'));
      expect(sent).toEqual([
        expect.objectContaining({
          partyId: 'p-1', currency: 'COP',
          lines: [{ method: 'cash', amount: '60000.5', currency: 'COP', rate: null, reference: null }],
          applications: [{ itemId: 'i-1', amount: null, creditAmount: null }],
        }),
      ]);
    });

    it('un saldo indexado se cobra en la moneda de la factura, a lo que vale hoy', async () => {
      const indexed = { indexed: true, currency: 'USD', documentCurrency: 'COP', balance: '4.5' };
      const calls = mockApi(me, {
        ...base,
        'GET /receivables/receivable/items/i-1': detail(indexed),
        'GET /receivables/receivable/items': () => [200, { items: [item(indexed)], nextCursor: null }],
        'GET /receivables/receipts/conversion': () => [200, { amount: '15525.0000', rate: '3450' }],
      });
      renderApp('/receivables/receipts/new?item=i-1');
      expect(await screen.findByLabelText('Valor')).toHaveValue('15525');
      expect(screen.getByLabelText('Moneda')).toHaveValue('COP');
      expect(calls.find((c) => c.includes('/conversion?'))).toMatch(/from=USD&to=COP&amount=4.5/);
    });

    it('si ya no tiene saldo lo dice y no marca nada', async () => {
      mockApi(me, { ...base, 'GET /receivables/receivable/items/i-1': detail({ balance: '0' }) });
      renderApp('/receivables/receipts/new?item=i-1');
      expect(await screen.findByText('Esa factura ya no tiene saldo por cobrar en esta empresa.')).toBeVisible();
      expect(screen.getByLabelText('Cliente')).toHaveValue('');
      expect(screen.getByLabelText('Valor')).toHaveValue('');
    });

    it('si alguien la cobra mientras tanto no registra un anticipo sin avisar', async () => {
      mockApi(me, {
        ...base,
        'GET /receivables/receivable/items/i-1': detail(),
        'GET /receivables/receivable/items': () => [200, { items: [item({ id: 'i-2', number: 'FAC-2' })], nextCursor: null }],
      });
      const user = userEvent.setup();
      renderApp('/receivables/receipts/new?item=i-1');
      expect(await screen.findByText(/La factura elegida ya no tiene saldo/)).toBeVisible();
      expect(screen.getByRole('button', { name: 'Registrar recibo' })).toBeDisabled();
      await user.click(screen.getByRole('button', { name: 'Seguir sin ella' }));
      expect(screen.getByRole('button', { name: 'Registrar recibo' })).toBeEnabled();
    });

    it('la muestra aunque el cliente tenga más facturas de las que caben en la lista', async () => {
      mockApi(me, {
        ...base,
        'GET /receivables/receivable/items/i-1': detail(),
        'GET /receivables/receivable/items': () => [200, { items: [item({ id: 'i-2', number: 'FAC-2' })], nextCursor: 'mas' }],
      });
      renderApp('/receivables/receipts/new?item=i-1');
      expect(await screen.findByRole('checkbox', { name: 'FAC-1' })).toBeChecked();
      expect(screen.getByRole('button', { name: 'Registrar recibo' })).toBeEnabled();
    });
  });

  it('muestra por qué la Api no lo aceptó y conserva lo escrito', async () => {
    mockApi(me, { ...base, 'POST /receivables/receipts': () => problem(409, 'receivables.application.exceeds_balance', { args: { item: 'FAC-1', balance: '10' } }) });
    const user = userEvent.setup();
    renderApp('/receivables/receipts/new');
    await user.selectOptions(await screen.findByLabelText('Cliente'), await screen.findByRole('option', { name: 'Tienda La 14 · 900500' }));
    await user.type(screen.getByLabelText('Valor'), '100');
    await user.click(screen.getByRole('button', { name: 'Registrar recibo' }));
    expect(await screen.findByText('Se aplica más que el saldo de FAC-1 (10).')).toBeVisible();
    expect(screen.getByLabelText('Valor')).toHaveValue('100');
  });
});

describe('Exportación contable', () => {
  it('avisa qué categorías no tienen cuenta y guarda un formato nuevo', async () => {
    const saved: unknown[] = [];
    const calls = mockApi(me, {
      ...base,
      'GET /receivables/accounting/layouts': () => [200, saved.length ? [saved[0]] : []],
      'GET /receivables/accounting/export': () => problem(400, 'receivables.export.unmapped_categories', { args: { categories: 'sales.revenue' } }),
      'PUT /receivables/accounting/layouts/contable': ({ body }) => {
        saved.push({ code: 'contable', ...(body as object) });
        return [200, saved[0]];
      },
    });
    const user = userEvent.setup();
    renderApp('/receivables/accounting-export');
    await user.click(await screen.findByRole('button', { name: 'Nuevo formato' }));
    await user.type(screen.getByLabelText('Nombre'), 'Mi contable');
    await user.type(screen.getByLabelText('Código'), 'contable');
    await user.type(screen.getByLabelText('Cuentas por categoría'), 'sales 4135');
    expect(screen.getByText(/No se entiende la línea «sales 4135»/)).toBeVisible();
    expect(screen.getByRole('button', { name: 'Guardar' })).toBeDisabled();
    await user.clear(screen.getByLabelText('Cuentas por categoría'));
    await user.type(screen.getByLabelText('Cuentas por categoría'), 'sales = 4135');
    await user.click(screen.getByRole('button', { name: 'Guardar' }));
    await waitFor(() => expect(toasts()).toContain('Formato Mi contable guardado.'));
    expect(saved[0]).toMatchObject({ delimiter: ';', decimalSeparator: ',', accounts: { sales: '4135' } });

    await waitFor(() => expect(screen.getByLabelText('Formato')).toHaveValue('contable'));
    await user.click(screen.getByRole('button', { name: 'Descargar archivo' }));
    expect(await screen.findByText('Hay movimientos sin cuenta en el formato: sales.revenue.')).toBeVisible();
    expect(calls.some((c) => c.includes('/accounting/export?companyId=c-1') && c.includes('layout=contable'))).toBe(true);
  });

  it('pide confirmar la revaluación y muestra su resultado', async () => {
    const sent: unknown[] = [];
    mockApi(me, {
      ...base,
      'GET /receivables/accounting/layouts': () => [200, []],
      'POST /receivables/revaluations': ({ body }) => {
        sent.push(body);
        return [200, { revaluationId: 'v-1', reversalId: 'v-2', lines: 2, difference: '15000' }];
      },
    });
    const user = userEvent.setup();
    renderApp('/receivables/accounting-export');
    await user.click(await screen.findByRole('button', { name: 'Revaluar' }));
    expect(sent).toEqual([]);
    await user.click(within(await screen.findByRole('dialog')).getByRole('button', { name: 'Revaluar' }));
    expect(await screen.findByText(/2 saldos revaluados/)).toHaveTextContent('15.000');
    expect(sent).toHaveLength(1);
  });
});

describe('Importes y periodos', () => {
  it('suma y resta sin coma flotante', () => {
    expect(sumDecimals(['0.1', '0.2'])).toBe('0.3');
    expect(sumDecimals([])).toBe('0');
    expect(sumDecimals(['99999999999999.9999', '0.0001'])).toBe('100000000000000');
    expect(subtractDecimals('10', '10.25')).toBe('-0.25');
  });

  it('propone el mes anterior, también en enero y en marzo', () => {
    expect(previousMonth('2027-01-15')).toEqual({ from: '2026-12-01', to: '2026-12-31' });
    expect(previousMonth('2028-03-01')).toEqual({ from: '2028-02-01', to: '2028-02-29' });
  });

  it('lee las cuentas por categoría y separa lo que no se entiende', () => {
    expect(parseAccounts('sales = 4135\n\n treasury.cash=1105 \nroto')).toEqual({ accounts: { sales: '4135', 'treasury.cash': '1105' }, invalid: ['roto'] });
  });
});
