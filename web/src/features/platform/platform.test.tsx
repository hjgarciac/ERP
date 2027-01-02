import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import type { Parameter, PlanCatalog, TenantDetail, Usage } from './api';
import { endOfDay, startOfDay } from './dates';
import type { CurrentIdentity } from '@/shared/auth/me';
import { mockApi, problem, renderApp, type Handler } from '@/test/app';
import i18n from '@/shared/i18n';

const me: CurrentIdentity = {
  userId: 'sub-1',
  tenantId: 't-1',
  username: 'ana@example.com',
  email: 'ana@example.com',
  displayName: 'Ana Pérez',
  language: 'es-CO',
  timeZone: 'America/Bogota',
  permissions: ['platform.parameters.read', 'platform.parameters.manage', 'platform.usage.read'],
  modules: ['platform', 'identity'],
  features: [],
  flags: [],
};

const nothing = { companies: null, branches: null, fiscalDocuments: null, users: null, storageBytes: null };

const catalog: PlanCatalog = {
  modules: [
    { code: 'platform', nameKey: 'plans.modules.platform', isCore: true },
    { code: 'sales', nameKey: 'plans.modules.sales', isCore: false },
    { code: 'purchasing', nameKey: 'plans.modules.purchasing', isCore: false },
  ],
  features: [{ code: 'lots_serials', moduleCode: 'sales', nameKey: 'plans.features.lots_serials' }],
  plans: [
    { code: 'entrepreneur', nameKey: 'plans.names.entrepreneur', modules: ['sales'], features: [], included: { ...nothing, fiscalDocuments: 300 } },
    { code: 'sme', nameKey: 'plans.names.sme', modules: ['sales', 'purchasing'], features: [], included: nothing },
  ],
  addOns: [{ code: 'users_5', nameKey: 'plans.add_ons.users_5', moduleCode: null }],
};

const tenant: TenantDetail = {
  id: 't-9',
  name: 'Ferretería El Tornillo',
  status: 'active',
  region: 'co',
  planCode: 'sme',
  modules: ['platform', 'sales', 'purchasing'],
  features: [],
  included: nothing,
  planHistory: [{ planCode: 'sme', validFrom: '2026-01-01T00:00:00Z', validTo: null }],
  addOns: [],
  exceptions: [],
};

const usage: Usage = {
  planCode: 'sme',
  metrics: [
    {
      metric: 'fiscal_documents',
      included: 300,
      months: [
        { period: '2026-03-01', value: 301, alertedAt: '2026-03-20T10:00:00Z' },
        { period: '2026-02-01', value: 12, alertedAt: null },
      ],
    },
    {
      metric: 'storage_bytes',
      included: 1073741824,
      months: [
        { period: '2026-03-01', value: 536870912, alertedAt: null },
        { period: '2026-02-01', value: 0, alertedAt: null },
      ],
    },
  ],
};

const alertPercentage: Parameter = {
  key: 'platform.usage.alert_percentage',
  module: 'platform',
  nameKey: 'parameters.platform.usage.alert_percentage',
  kind: 'integer',
  level: 'tenant',
  value: '100',
  defaultValue: '100',
  source: null,
  valueId: null,
  minimum: '50',
  maximum: '100',
  options: [],
};

const consoleRoutes: Record<string, Handler> = {
  'GET /platform/plans': () => [200, catalog],
  'GET /platform/tenants': () => [
    200,
    { items: [{ id: 't-9', name: tenant.name, status: 'active', planCode: 'sme', region: 'co' }], nextCursor: null },
  ],
  'GET /platform/tenants/t-9': () => [200, tenant],
  'GET /platform/tenants/t-9/usage': () => [200, usage],
  'GET /platform/tenants/t-9/flags': () => [
    200,
    {
      flags: [
        { name: 'platform.tenant_usage', descriptionKey: 'flags.platform.tenant_usage', percentage: 10, decision: null, enabled: false },
      ],
    },
  ],
};

describe('consola de plataforma', () => {
  it('una cuenta sin tenant entra directamente a la consola', async () => {
    mockApi(me, { ...consoleRoutes, 'GET /me': () => problem(403, 'tenant.missing') });
    const router = renderApp('/');

    expect(await screen.findByRole('link', { name: tenant.name })).toHaveAttribute('href', '/platform/tenants/t-9');
    expect(router.state.location.pathname).toBe('/platform');
    expect(screen.getByRole('cell', { name: 'Pyme' })).toBeInTheDocument();
  });

  it('quien no es operador no ve la consola', async () => {
    mockApi(me, { 'GET /platform/plans': () => problem(403, 'auth.forbidden') });
    renderApp('/platform/plans');

    expect(await screen.findByRole('heading', { name: 'Sin acceso' })).toBeInTheDocument();
    expect(screen.queryByRole('navigation')).not.toBeInTheDocument();
  });

  it('al bajar de plan avisa qué módulos se pierden antes de aplicarlo', async () => {
    const bodies: unknown[] = [];
    let current = tenant;
    mockApi(me, {
      ...consoleRoutes,
      'GET /platform/tenants/t-9': () => [200, current],
      'PUT /platform/tenants/t-9/plan': ({ body, key }) => {
        bodies.push(body);
        expect(key).toBeTruthy();
        current = { ...tenant, planCode: 'entrepreneur', modules: ['platform', 'sales'] };
        return [204];
      },
    });
    renderApp('/platform/tenants/t-9');

    await userEvent.selectOptions(await screen.findByLabelText('Plan contratado'), 'Emprendedor');
    await userEvent.click(screen.getByRole('button', { name: 'Cambiar plan' }));
    const dialog = await screen.findByRole('dialog', { name: '¿Cambiar Ferretería El Tornillo al plan Emprendedor?' });
    expect(dialog).toHaveTextContent('dejarán de entrar a: Compras');
    expect(bodies).toEqual([]);
    await userEvent.click(within(dialog).getByRole('button', { name: 'Cambiar plan' }));

    await waitFor(() => expect(bodies).toEqual([{ plan: 'entrepreneur' }]));
    expect(await screen.findByText('No incluido')).toBeInTheDocument();
  });

  it('una excepción se concede por módulo o funcionalidad hasta el final del día elegido', async () => {
    const bodies: unknown[] = [];
    mockApi(me, {
      ...consoleRoutes,
      'POST /platform/tenants/t-9/exceptions': ({ body }) => {
        bodies.push(body);
        return bodies.length === 1 ? problem(400, 'platform.subscription.period_invalid') : [204];
      },
    });
    renderApp('/platform/tenants/t-9');

    await userEvent.click(await screen.findByRole('button', { name: 'Añadir excepción' }));
    const dialog = await screen.findByRole('dialog');
    await userEvent.type(within(dialog).getByLabelText('Motivo'), 'Piloto');
    await userEvent.click(within(dialog).getByRole('button', { name: 'Guardar' }));
    expect(await within(dialog).findByRole('alert')).toHaveTextContent('Revisa las fechas');
    await userEvent.type(within(dialog).getByLabelText('Hasta (incluido)'), '2026-12-31');
    await userEvent.click(within(dialog).getByRole('button', { name: 'Guardar' }));

    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    expect(bodies[1]).toEqual({
      module: null,
      feature: 'lots_serials',
      reason: 'Piloto',
      validFrom: null,
      validTo: new Date(2027, 0, 1).toISOString(),
    });
  });

  it('muestra el uso con su aviso y decide un flag para el tenant', async () => {
    let sent: unknown;
    mockApi(me, {
      ...consoleRoutes,
      'PUT /platform/tenants/t-9/flags/platform.tenant_usage': ({ body }) => {
        sent = body;
        return [204];
      },
    });
    renderApp('/platform/tenants/t-9');

    const row = await screen.findByRole('row', { name: /Documentos fiscales emitidos/ });
    expect(within(row).getByRole('cell', { name: /301.*Aviso/ })).toBeInTheDocument();
    expect(screen.getByRole('row', { name: /Almacenamiento.*1 GB.*0,5 GB/ })).toBeInTheDocument();
    await userEvent.selectOptions(await screen.findByRole('combobox', { name: /Plan y uso/ }), 'Siempre');

    await waitFor(() => expect(sent).toEqual({ enabled: true }));
  });

  it('compara los planes y cambia el porcentaje de despliegue', async () => {
    let percentage = 10;
    mockApi(me, {
      ...consoleRoutes,
      'GET /platform/flags': () => [
        200,
        { flags: [{ name: 'platform.tenant_usage', descriptionKey: 'flags.platform.tenant_usage', percentage }] },
      ],
      'PUT /platform/flags/platform.tenant_usage': ({ body }) => {
        percentage = (body as { percentage: number }).percentage;
        return [204];
      },
    });
    renderApp('/platform/plans');
    expect(await screen.findByRole('row', { name: 'Compras No incluido Incluido' })).toBeInTheDocument();
    expect(screen.getByRole('row', { name: 'Documentos fiscales al mes 300 Sin límite' })).toBeInTheDocument();

    await userEvent.click(screen.getByRole('link', { name: 'Despliegue' }));
    const input = await screen.findByLabelText('Organizaciones (%)');
    await userEvent.clear(input);
    await userEvent.type(input, '50');
    await userEvent.click(screen.getByRole('button', { name: 'Guardar' }));

    await waitFor(() => expect(percentage).toBe(50));
  });
});

describe('panel del administrador del tenant', () => {
  it('agrupa los parámetros por módulo, guarda con el valor leído y vuelve al valor por defecto', async () => {
    const bodies: unknown[] = [];
    let current = alertPercentage;
    mockApi(me, {
      'GET /platform/parameters': () => [
        200,
        {
          parameters: [
            current,
            {
              ...alertPercentage,
              key: 'sales.orders.approval_required',
              nameKey: 'parameters.sales.orders.approval_required',
              module: 'sales',
              kind: 'boolean',
              value: 'false',
              defaultValue: 'false',
              minimum: null,
              maximum: null,
            },
          ],
        },
      ],
      'PUT /platform/parameters/platform.usage.alert_percentage': ({ body }) => {
        bodies.push(body);
        const { value } = body as { value: string | null };
        current = value === null ? alertPercentage : { ...alertPercentage, value, source: 'tenant', valueId: 'v-1' };
        return [200, current];
      },
    });
    renderApp('/admin/parameters');

    const platform = await screen.findByRole('region', { name: 'Plataforma' });
    expect(within(screen.getByRole('region', { name: 'Ventas' })).getByRole('combobox')).toHaveValue('false');
    const input = within(platform).getByLabelText('Aviso de consumo (%)');
    expect(input).toHaveAccessibleDescription(/Entre 50 y 100\. Por defecto: 100\./);
    await userEvent.clear(input);
    await userEvent.type(input, '80');
    await userEvent.click(within(platform).getByRole('button', { name: 'Guardar' }));

    await waitFor(() => expect(within(platform).getByRole('button', { name: /Volver al valor por defecto/ })).toBeEnabled());
    await userEvent.click(within(platform).getByRole('button', { name: /Volver al valor por defecto/ }));

    await waitFor(() =>
      expect(bodies).toEqual([
        { companyId: null, branchId: null, value: '80', valueId: null },
        { companyId: null, branchId: null, value: null, valueId: 'v-1' },
      ]),
    );
    await waitFor(() => expect(within(platform).getByLabelText('Aviso de consumo (%)')).toHaveValue(100));
  });

  it('fija un parámetro solo para una empresa o sucursal y dice de dónde sale el que heredan', async () => {
    const calls: unknown[] = [];
    const reference: Parameter = {
      ...alertPercentage,
      key: 'sales.bimonetary.reference_currency',
      nameKey: 'parameters.sales.bimonetary.reference_currency',
      module: 'sales',
      kind: 'text',
      level: 'branch',
      value: 'USD',
      defaultValue: '',
      source: 'tenant',
      valueId: 'v-tenant',
      minimum: null,
      maximum: null,
    };
    let own: Parameter | null = null;
    const company = (id: string, legalName: string) => ({ id, legalName, baseCurrency: 'COP', isActive: true });
    const branch = (id: string, companyId: string, name: string) => ({ id, companyId, code: id, name, timeZone: 'America/Bogota', isActive: true });
    mockApi(me, {
      'GET /organization/context': () => [
        200,
        {
          companies: [company('c-1', 'Empresa Uno'), company('c-2', 'Empresa Dos')],
          branches: [branch('b-1', 'c-1', 'Norte'), branch('b-2', 'c-2', 'Sur')],
          warehouses: [],
        },
      ],
      'GET /platform/parameters': ({ url }) => {
        const [companyId, branchId] = [url.searchParams.get('companyId'), url.searchParams.get('branchId')];
        if (companyId === null) return [200, { parameters: [reference, alertPercentage] }];
        const inherited: Parameter = own ? { ...own, source: 'company', valueId: null } : { ...reference, valueId: null };
        return [200, { parameters: [branchId === null && own ? own : inherited] }];
      },
      'GET /platform/parameters/sales.bimonetary.reference_currency/history': ({ url }) => {
        calls.push(url.search);
        return [200, { changes: [] }];
      },
      'PUT /platform/parameters/sales.bimonetary.reference_currency': ({ body }) => {
        calls.push(body);
        const { value } = body as { value: string | null };
        own = value === null ? null : { ...reference, value, source: 'company', valueId: 'v-company' };
        return [200, own ?? { ...reference, valueId: null }];
      },
    });
    renderApp('/admin/parameters');
    const user = userEvent.setup();
    const input = () => screen.findByLabelText('Moneda de referencia');

    expect(await screen.findByLabelText('Aviso de consumo (%)')).toBeVisible();
    expect(screen.queryByLabelText('Sucursal')).not.toBeInTheDocument();
    await user.selectOptions(await screen.findByLabelText('Empresa'), 'Empresa Uno');
    expect(await input()).toHaveAccessibleDescription(/rige el de toda la organización: USD\./);
    expect(screen.queryByLabelText('Aviso de consumo (%)')).not.toBeInTheDocument();
    expect(within(screen.getByLabelText('Sucursal')).queryByText('Sur')).not.toBeInTheDocument();

    // Lo heredado se puede fijar tal cual, para que no cambie con el nivel superior.
    expect(screen.getByRole('button', { name: 'Guardar' })).toBeEnabled();
    await user.clear(await input());
    await user.click(screen.getByRole('button', { name: 'Guardar' }));
    await waitFor(() => expect(screen.getByLabelText('Moneda de referencia')).toHaveAccessibleDescription(/Tiene valor propio aquí\./));
    expect(await input()).toHaveValue('');
    expect(screen.getByRole('button', { name: 'Guardar' })).toBeDisabled();

    await user.selectOptions(screen.getByLabelText('Sucursal'), 'Norte');
    expect(await input()).toHaveAccessibleDescription(/rige el de la empresa: vacío\./);
    await user.click(screen.getByRole('button', { name: 'Historial de Moneda de referencia' }));
    expect(await screen.findByText('Nunca se ha cambiado.')).toBeVisible();
    await user.keyboard('{Escape}');

    await user.selectOptions(screen.getByLabelText('Sucursal'), 'Toda la empresa');
    await input();
    await user.click(screen.getByRole('button', { name: 'Quitar el valor propio de Moneda de referencia' }));
    await waitFor(() => expect(screen.getByLabelText('Moneda de referencia')).toHaveValue('USD'));
    expect(calls).toEqual([
      { companyId: 'c-1', branchId: null, value: '', valueId: null },
      '?companyId=c-1&branchId=b-1',
      { companyId: 'c-1', branchId: null, value: null, valueId: 'v-company' },
    ]);
  });

  it('muestra el historial y, sin permiso para cambiar, solo permite leer', async () => {
    mockApi(
      { ...me, permissions: ['platform.parameters.read'] },
      {
        'GET /platform/parameters': () => [200, { parameters: [alertPercentage] }],
        'GET /platform/parameters/platform.usage.alert_percentage/history': () => [
          200,
          { changes: [{ value: '80', validFrom: '2026-03-01T15:00:00Z', setBy: 'Ana Pérez', validTo: '2026-03-02T15:00:00Z', closedBy: null }] },
        ],
      },
    );
    renderApp('/admin/parameters');

    expect(await screen.findByLabelText('Aviso de consumo (%)')).toBeDisabled();
    expect(screen.queryByRole('button', { name: 'Guardar' })).not.toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: /Historial/ }));

    const dialog = await screen.findByRole('dialog');
    expect(await within(dialog).findByText(/Lo puso Ana Pérez/)).toBeInTheDocument();
    expect(within(dialog).getByText(/un usuario que ya no existe/)).toBeInTheDocument();
  });

  it('el administrador ve su plan y su uso', async () => {
    mockApi({ ...me, flags: ['platform.tenant_usage'] }, { 'GET /platform/usage': () => [200, usage] });
    renderApp('/admin/usage');

    expect(await screen.findByText('Pyme')).toBeInTheDocument();
    expect(screen.getByRole('row', { name: /Documentos fiscales emitidos/ })).toBeInTheDocument();
  });
});

describe('vigencias', () => {
  it('el día final queda incluido y vacío significa sin fecha', () => {
    expect(startOfDay('2026-03-10')).toBe(new Date(2026, 2, 10).toISOString());
    expect(endOfDay('2026-03-31')).toBe(new Date(2026, 3, 1).toISOString());
    expect([startOfDay(''), endOfDay('')]).toEqual([null, null]);
  });
});

describe('Textos de los parámetros', () => {
  // Las claves y opciones que definen SalesParameters e InventoryParameters: sin texto, la pantalla muestra la clave cruda.
  // Los booleanos no llevan opciones: se leen Sí y No.
  const keys: Record<string, string[]> = {
    'inventory.costing.scope': ['company', 'warehouse'],
    'inventory.adjustments.approval_required': [],
    'inventory.movements.max_backdate_days': [],
    'inventory.opening_balances.lock_after_first_document': [],
    'sales.credit.on_exceeded': ['block', 'approval'],
    'sales.bimonetary.rate_fixing': ['issue', 'draft'],
    'sales.bimonetary.reference_currency': [],
    'sales.kits.price_allocation': ['list_price', 'quantity'],
    'sales.orders.reservation_days': [],
    'sales.quotes.validity_days': [],
  };

  it.each(['es-CO', 'en-US'])('los de ventas e inventario tienen nombre, ayuda y opciones en %s', (lng) => {
    for (const [key, options] of Object.entries(keys)) {
      const name = `platform:parameters.${key}`;
      expect(i18n.exists(name, { lng }), name).toBe(true);
      expect(i18n.exists(`${name}_help`, { lng }), `${name}_help`).toBe(true);
      for (const option of options) {
        expect(i18n.exists(`${name}_options.${option}`, { lng }), `${name}_options.${option}`).toBe(true);
      }
    }
    // La moneda de referencia vacía se anuncia como «Por defecto: vacío.», no «Por defecto: .».
    expect(i18n.exists('platform:parametersPage.empty', { lng })).toBe(true);
  });
});
