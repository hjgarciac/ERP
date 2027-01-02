import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { permissions, type Party, type PartyDetail, type PartyOptions, type PartyRole, type TaxAttribute } from './api';
import { validityOn } from '@/shared/lib/validity';
import type { CurrentIdentity } from '@/shared/auth/me';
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
  modules: ['parties'],
  features: [],
  flags: [],
};

const options: PartyOptions = {
  perCompany: false,
  idTypes: [
    { code: 'tax_id', name: 'Identificación tributaria', country: null, kinds: ['person', 'organization'], hasCheckDigit: true, digitsOnly: false, help: null },
    { code: 'passport', name: 'Pasaporte', country: null, kinds: ['person'], hasCheckDigit: false, digitsOnly: false, help: 'Con sus letras: AB123456.' },
    { code: 'co_cc', name: 'Cédula de ciudadanía', country: 'CO', kinds: ['person'], hasCheckDigit: false, digitsOnly: true, help: null },
  ],
  roles: ['customer', 'supplier', 'salesperson'],
  currencies: ['COP'],
  priceLists: [],
  taxAttributes: [
    {
      key: 'sample.regime',
      name: 'Régimen',
      multiple: false,
      options: [
        { value: 'general', name: 'General' },
        { value: 'simplified', name: 'Simplificado' },
      ],
    },
  ],
};

const party: Party = {
  id: 'p-1',
  companyId: null,
  kind: 'organization',
  idType: 'tax_id',
  idNumber: '900123',
  idCheckDigit: '7',
  firstName: null,
  middleName: null,
  lastName: null,
  secondLastName: null,
  legalName: 'Comercial Uno',
  tradeName: null,
  displayName: 'Comercial Uno',
  isActive: true,
  rowVersion: 5,
};
const customer: PartyRole = {
  role: 'customer',
  isActive: true,
  paymentTermDays: 30,
  priceListId: null,
  creditLimit: '1000.0000',
  creditCurrency: 'COP',
  creditUsed: '1200',
  creditAvailable: '-200.0000',
  salespersonId: 's-9',
  salespersonName: 'Vendedor retirado',
  rowVersion: 8,
};
const detail: PartyDetail = { party, roles: [customer], contacts: [], addresses: [] };

const attribute = (id: string, value: string, validFrom: string, validTo: string | null, isVoided = false): TaxAttribute => ({
  id,
  key: 'sample.regime',
  value,
  validFrom,
  validTo,
  isVoided,
  rowVersion: 1,
});

const page = (...items: unknown[]): [number, unknown] => [200, { items, nextCursor: null }];
const listItem = (id: string, displayName: string, roles: string[]) => ({ ...party, id, displayName, roles });
const routes = (extra: Record<string, Handler> = {}): Record<string, Handler> => ({
  'GET /parties': () => page(listItem('p-1', 'Comercial Uno', ['customer'])),
  'GET /parties/options': () => [200, options],
  'GET /parties/p-1': () => [200, detail],
  ...extra,
});
const slow = { timeout: 5000 };

describe('validityOn', () => {
  it('cuenta los dos extremos', () => {
    const value = attribute('a', 'general', '2026-01-01', '2026-06-30');
    expect(['2025-12-31', '2026-01-01', '2026-06-30', '2026-07-01'].map((date) => validityOn(value, date))).toEqual([
      'future',
      'current',
      'current',
      'past',
    ]);
    expect(validityOn({ ...value, isVoided: true }, '2026-01-01')).toBe('voided');
  });
});

describe('lista de terceros', () => {
  it('busca por lo escrito y filtra por rol', async () => {
    const calls = mockApi(me, routes());
    renderApp('/parties');
    const user = userEvent.setup();

    const link = await screen.findByRole('link', { name: 'Comercial Uno' }, slow);
    expect(link).toHaveAttribute('href', '/parties/p-1');
    expect(screen.getByText('900123-7')).toBeInTheDocument();
    await user.type(screen.getByRole('searchbox'), 'pérez');
    await user.selectOptions(screen.getByRole('combobox', { name: /Roles/ }), 'Proveedor');

    await waitFor(() => {
      const url = new URL(calls.findLast((c) => c.startsWith('GET /parties?'))!.slice(4), 'http://x');
      expect([url.searchParams.get('search'), url.searchParams.get('role')]).toEqual(['pérez', 'supplier']);
    });
  });

  it('crea una persona, explica que la identificación se repite y abre su ficha', async () => {
    const sent: Record<string, unknown>[] = [];
    mockApi(
      me,
      routes({
        'POST /parties': ({ body }) => {
          sent.push(body as Record<string, unknown>);
          return sent.length === 1 ? problem(409, 'parties.identification.taken') : [201, party];
        },
      }),
    );
    const router = renderApp('/parties');
    const user = userEvent.setup();

    await user.click(await screen.findByRole('button', { name: 'Nuevo tercero' }, slow));
    const dialog = within(screen.getByRole('dialog'));
    expect(await dialog.findByLabelText('Dígito de verificación')).toBeInTheDocument();
    expect(dialog.queryByLabelText('Empresa')).not.toBeInTheDocument();
    await user.selectOptions(dialog.getByLabelText('Tipo de persona'), 'Persona natural');
    await user.selectOptions(dialog.getByLabelText('Tipo de identificación'), 'Pasaporte');
    expect(dialog.queryByLabelText('Dígito de verificación')).not.toBeInTheDocument();
    await user.type(dialog.getByLabelText('Número de identificación'), 'AB1');
    await user.type(dialog.getByLabelText('Primer nombre'), 'Ana');
    expect(dialog.getByRole('button', { name: 'Guardar' })).toBeDisabled();
    await user.type(dialog.getByLabelText('Primer apellido'), 'Pérez');
    await user.click(dialog.getByRole('button', { name: 'Guardar' }));
    expect(await dialog.findByRole('alert')).toHaveTextContent('Ya hay un tercero con ese tipo y número de identificación.');

    await user.type(dialog.getByLabelText('Número de identificación'), '2');
    await user.click(dialog.getByRole('button', { name: 'Guardar' }));
    await waitFor(() => expect(router.state.location.pathname).toBe('/parties/p-1'));
    expect(sent[1]).toMatchObject({ kind: 'person', idType: 'passport', idNumber: 'AB12', idCheckDigit: null, legalName: null, companyId: null });
  });

  it('en un tipo de solo números, el número de identificación descarta lo demás', async () => {
    const sent: Record<string, unknown>[] = [];
    mockApi(
      me,
      routes({
        'POST /parties': ({ body }) => {
          sent.push(body as Record<string, unknown>);
          return [201, party];
        },
      }),
    );
    renderApp('/parties');
    const user = userEvent.setup();

    await user.click(await screen.findByRole('button', { name: 'Nuevo tercero' }, slow));
    const dialog = within(screen.getByRole('dialog'));
    await user.selectOptions(await dialog.findByLabelText('Tipo de persona'), 'Persona natural');
    // Lo escrito con otro tipo pierde las letras al pasar a uno de solo números.
    await user.selectOptions(dialog.getByLabelText('Tipo de identificación'), 'Pasaporte');
    expect(dialog.getByLabelText('Número de identificación')).toHaveAccessibleDescription('Con sus letras: AB123456.');
    await user.type(dialog.getByLabelText('Número de identificación'), 'AB12');
    await user.selectOptions(dialog.getByLabelText('Tipo de identificación'), 'Cédula de ciudadanía (CO)');
    const number = dialog.getByLabelText('Número de identificación');
    expect(number).toHaveDisplayValue('12');
    expect(number).toHaveAttribute('inputmode', 'numeric');
    expect(dialog.getByText('Solo números, sin puntos ni guiones.')).toBeVisible();

    await user.type(number, '.3x4-5');
    expect(number).toHaveDisplayValue('12345');
    await user.type(dialog.getByLabelText('Primer nombre'), 'Ana');
    await user.type(dialog.getByLabelText('Primer apellido'), 'Pérez');
    await user.click(dialog.getByRole('button', { name: 'Guardar' }));
    await waitFor(() => expect(sent[0]).toMatchObject({ idType: 'co_cc', idNumber: '12345' }));
  });

  it('pide la empresa si cada una lleva sus terceros', async () => {
    const sent: unknown[] = [];
    const company = (id: string, legalName: string) => ({ id, legalName, baseCurrency: 'COP', isActive: true });
    mockApi(
      me,
      routes({
        'GET /organization/context': () => [200, { companies: [company('c-1', 'Uno'), company('c-2', 'Dos')], branches: [], warehouses: [] }],
        'GET /parties/options': () => [200, { ...options, perCompany: true }],
        'POST /parties': ({ body }) => {
          sent.push(body);
          return [201, party];
        },
      }),
    );
    renderApp('/parties');
    const user = userEvent.setup();

    await user.click(await screen.findByRole('button', { name: 'Nuevo tercero' }, slow));
    const dialog = within(screen.getByRole('dialog'));
    expect(await dialog.findByLabelText('Empresa')).toHaveDisplayValue('Uno');
    await user.selectOptions(dialog.getByLabelText('Empresa'), 'Dos');
    await user.type(dialog.getByLabelText('Número de identificación'), '1');
    await user.type(dialog.getByLabelText('Razón social'), 'X');
    await user.click(dialog.getByRole('button', { name: 'Guardar' }));
    await waitFor(() => expect(sent[0]).toMatchObject({ companyId: 'c-2' }));
  });
});

describe('ficha de un tercero', () => {
  it('muestra el crédito disponible y conserva lo asignado al editar el rol', async () => {
    const sent: unknown[] = [];
    const calls = mockApi(
      me,
      routes({
        'GET /parties': () => page({ ...listItem('s-1', 'Luis Rojas', ['salesperson']) }),
        'PUT /parties/p-1/roles/customer': ({ body }) => {
          sent.push(body);
          return [200, customer];
        },
      }),
    );
    const router = renderApp('/parties/p-1');
    const user = userEvent.setup();

    await user.click(await screen.findByRole('tab', { name: 'Roles' }, slow));
    expect(router.state.location.href).toBe('/parties/p-1?tab=roles');
    const card = within(await screen.findByRole('region', { name: 'Cliente' }));
    expect(card.getByText('30 días')).toBeInTheDocument();
    expect(card.getByText(/-.*200(,00)?$/)).toBeInTheDocument();
    expect(within(screen.getByRole('region', { name: 'Proveedor' })).getByText('No tiene este rol.')).toBeInTheDocument();

    await user.click(card.getByRole('button', { name: 'Editar el rol Cliente' }));
    const dialog = within(screen.getByRole('dialog'));
    await dialog.findByRole('option', { name: 'Luis Rojas' });
    expect(dialog.getByLabelText('Vendedor asignado')).toHaveDisplayValue('Vendedor retirado');
    await user.clear(dialog.getByLabelText('Límite de crédito'));
    await user.click(dialog.getByRole('button', { name: 'Guardar' }));
    await waitFor(() => expect(sent).toHaveLength(1));
    expect(sent[0]).toEqual({
      isActive: true,
      paymentTermDays: '30',
      priceListId: null,
      creditLimit: null,
      creditCurrency: null,
      salespersonId: 's-9',
      rowVersion: 8,
    });
    // Tras guardar se lee de nuevo la ficha.
    await waitFor(() => expect(calls.filter((c) => c === 'GET /parties/p-1')).toHaveLength(2));
  });

  it('al cambiar otro dato del rol, devuelve el límite de crédito con todas sus cifras', async () => {
    const sent: unknown[] = [];
    const creditLimit = '999999999999999.9999';
    mockApi(
      { ...me, permissions: [permissions.read, permissions.manage] },
      routes({
        'GET /parties': () => page(),
        'GET /parties/p-1': () => [200, { ...detail, roles: [{ ...customer, creditLimit }] }],
        'PUT /parties/p-1/roles/customer': ({ body }) => {
          sent.push(body);
          return [200, customer];
        },
      }),
    );
    renderApp('/parties/p-1?tab=roles');
    const user = userEvent.setup();

    await user.click(await screen.findByRole('button', { name: 'Editar el rol Cliente' }, slow));
    const dialog = within(screen.getByRole('dialog'));
    const days = dialog.getByLabelText('Plazo de pago (días)');
    await user.clear(days);
    await user.type(days, '60');
    await user.click(dialog.getByRole('button', { name: 'Guardar' }));
    await waitFor(() => expect(sent[0]).toMatchObject({ paymentTermDays: '60', creditLimit, creditCurrency: 'COP' }));
  });

  it('al editar conserva el tipo de identificación de un país que ya no se ofrece', async () => {
    const sent: Record<string, unknown>[] = [];
    const foreign = { ...party, idType: 'xx_company' };
    mockApi(
      me,
      routes({
        'GET /parties/p-1': () => [200, { ...detail, party: foreign }],
        'PUT /parties/p-1': ({ body }) => {
          sent.push(body as Record<string, unknown>);
          return [200, foreign];
        },
      }),
    );
    renderApp('/parties/p-1');
    const user = userEvent.setup();

    await user.click(await screen.findByRole('button', { name: 'Editar' }, slow));
    const dialog = within(screen.getByRole('dialog'));
    expect(await dialog.findByLabelText('Tipo de identificación')).toHaveValue('xx_company');
    await user.click(dialog.getByRole('button', { name: 'Guardar' }));
    await waitFor(() => expect(sent[0]).toMatchObject({ idType: 'xx_company', idNumber: '900123', idCheckDigit: '7' }));
  });

  it('sin el permiso de crédito, el límite se ve pero no se cambia', async () => {
    mockApi({ ...me, permissions: [permissions.read, permissions.manage] }, routes({ 'GET /parties': () => page() }));
    renderApp('/parties/p-1?tab=roles');
    const user = userEvent.setup();

    await user.click(await screen.findByRole('button', { name: 'Editar el rol Cliente' }, slow));
    const dialog = within(screen.getByRole('dialog'));
    expect(dialog.getByLabelText('Límite de crédito')).toBeDisabled();
    expect(dialog.getByLabelText('Moneda')).toBeDisabled();
    expect(dialog.getByLabelText('Plazo de pago (días)')).toBeEnabled();
  });

  it('agrega el primer contacto como principal y una dirección con su municipio', async () => {
    const sent: unknown[] = [];
    const record: Handler = ({ body }) => {
      sent.push(body);
      return [200, {}];
    };
    mockApi(
      me,
      routes({
        'GET /organization/options': () => [
          200,
          { countries: ['CO', 'VE'], currencies: [], documentTypes: [], localizationPackages: [] },
        ],
        'POST /parties/p-1/contacts': record,
        'POST /parties/p-1/addresses': record,
      }),
    );
    renderApp('/parties/p-1?tab=contacts');
    const user = userEvent.setup();

    await user.click(await screen.findByRole('button', { name: 'Nuevo contacto' }, slow));
    await user.type(within(screen.getByRole('dialog')).getByLabelText('Nombre'), 'Luis');
    await user.click(screen.getByRole('button', { name: 'Guardar' }));
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    expect(sent[0]).toMatchObject({ name: 'Luis', email: null, isPrimary: true, rowVersion: null });

    await user.click(screen.getByRole('tab', { name: 'Direcciones' }));
    await user.click(await screen.findByRole('button', { name: 'Nueva dirección' }));
    const dialog = within(screen.getByRole('dialog'));
    await user.type(await dialog.findByLabelText('Nombre'), 'Oficina');
    await user.type(dialog.getByLabelText('Dirección'), 'Calle 1');
    await user.selectOptions(dialog.getByLabelText('País'), 'Colombia');
    await user.type(dialog.getByLabelText('Código de municipio'), '001');
    await user.click(dialog.getByRole('button', { name: 'Guardar' }));
    await waitFor(() => expect(sent).toHaveLength(2));
    expect(sent[1]).toMatchObject({ name: 'Oficina', countryCode: 'CO', municipalityCode: '001', isPrimary: true });
  });

  it('la línea de tiempo resalta lo vigente en la fecha elegida y permite registrar y anular', async () => {
    const sent: unknown[] = [];
    let history = [
      attribute('t-3', 'simplified', '2026-07-01', null),
      attribute('t-2', 'simplified', '2026-03-01', null, true),
      attribute('t-1', 'general', '2025-01-01', '2026-06-30'),
    ];
    mockApi(
      me,
      routes({
        'GET /parties/p-1/tax-attributes': () => [200, { items: history }],
        'POST /parties/p-1/tax-attributes': ({ body }) => {
          sent.push(body);
          return [200, history[0]];
        },
        'DELETE /parties/p-1/tax-attributes/t-3': ({ key }) => {
          expect(key).toBeTruthy();
          history = history.map((a) => (a.id === 't-3' ? { ...a, isVoided: true } : a));
          return [204];
        },
      }),
    );
    renderApp('/parties/p-1?tab=tax');
    const user = userEvent.setup();

    const timeline = within(await screen.findByRole('list', { name: 'Historial de Régimen' }, slow));
    expect(timeline.getAllByRole('listitem')).toHaveLength(3);
    const date = screen.getByLabelText('Ver a la fecha');
    const current = () => timeline.getAllByRole('listitem').filter((item) => item.hasAttribute('aria-current'));
    for (const [day, value] of [
      ['2026-06-30', 'General'],
      ['2026-07-01', 'Simplificado'],
    ] as const) {
      await user.clear(date);
      await user.type(date, day);
      expect(current()).toHaveLength(1);
      expect(current()[0]).toHaveTextContent(`${value}Vigente`);
    }

    await user.click(screen.getByRole('button', { name: 'Registrar un valor de Régimen' }));
    const dialog = within(screen.getByRole('dialog'));
    await user.selectOptions(dialog.getByLabelText('Valor'), 'General');
    await user.clear(dialog.getByLabelText('Rige desde'));
    await user.type(dialog.getByLabelText('Rige desde'), '2027-01-01');
    await user.click(dialog.getByRole('button', { name: 'Guardar' }));
    await waitFor(() => expect(sent).toEqual([{ key: 'sample.regime', value: 'general', validFrom: '2027-01-01', validTo: null }]));

    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    await user.click(timeline.getByRole('button', { name: 'Anular Simplificado' }));
    await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Anular' }));
    await waitFor(() => expect(timeline.getAllByText('Anulado')).toHaveLength(2));
  });

  it('un atributo que admite varios valores los muestra todos vigentes', async () => {
    const duties = {
      key: 'sample.duties',
      name: 'Responsabilidades',
      multiple: true,
      options: [
        { value: 'a', name: 'Una' },
        { value: 'b', name: 'Otra' },
      ],
    };
    const history = [attribute('t-1', 'a', '2025-01-01', null), attribute('t-2', 'b', '2025-01-01', null)].map((a) => ({ ...a, key: duties.key }));
    mockApi(
      me,
      routes({
        'GET /parties/options': () => [200, { ...options, taxAttributes: [duties] }],
        'GET /parties/p-1/tax-attributes': () => [200, { items: history }],
      }),
    );
    renderApp('/parties/p-1?tab=tax');
    const user = userEvent.setup();

    const card = within(await screen.findByLabelText('Responsabilidades', {}, slow));
    expect(card.getByText(/^Una, Otra el /)).toBeVisible();
    expect(card.getAllByRole('listitem').filter((item) => item.hasAttribute('aria-current'))).toHaveLength(2);
    await user.click(card.getByRole('button', { name: 'Registrar un valor de Responsabilidades' }));
    expect(screen.getByRole('dialog')).toHaveTextContent('Se suma a los demás');
  });

  it('quien solo consulta no ve acciones', async () => {
    mockApi(
      { ...me, permissions: [permissions.read] },
      routes({ 'GET /parties/p-1/tax-attributes': () => [200, { items: [attribute('t-1', 'general', '2025-01-01', null)] }] }),
    );
    renderApp('/parties/p-1?tab=tax');
    const user = userEvent.setup();

    await screen.findByRole('list', { name: 'Historial de Régimen' }, slow);
    for (const tab of ['Atributos fiscales', 'Roles', 'Contactos', 'Direcciones', 'General']) {
      await user.click(screen.getByRole('tab', { name: tab }));
      const panel = within(screen.getByRole('tabpanel'));
      expect(panel.queryByRole('button')).not.toBeInTheDocument();
    }
    expect(screen.queryByRole('button', { name: 'Editar' })).not.toBeInTheDocument();
  });
});
