import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { INBOX_REFRESH_MS, permissions, toFiscalDocumentsSearch, type FiscalConnection, type FiscalDelivery, type FiscalDocument, type FiscalProvider, type FiscalRound } from './api';
import type { CurrentIdentity } from '@/shared/auth/me';
import { mockApi, problem, renderApp, type Handler } from '@/test/app';

const me: CurrentIdentity = {
  userId: 'sub-1',
  tenantId: 't-1',
  username: 'contador@example.com',
  email: 'contador@example.com',
  displayName: 'Contador',
  language: 'es-CO',
  timeZone: 'America/Bogota',
  permissions: Object.values(permissions),
  modules: ['localization'],
  features: ['e_invoicing'],
  flags: [],
};
const mark = 'SIMULADO, SIN VALIDEZ FISCAL';

const simulator: FiscalProvider = {
  code: 'simulated',
  name: 'Simulador',
  environments: ['simulated'],
  contracts: ['default', 'own'],
  fields: [
    {
      key: 'scenario', name: 'Qué debe contestar', required: false, secret: false,
      options: [{ value: 'accept', name: 'Acepta' }, { value: 'reject', name: 'Rechaza' }],
    },
  ],
};
const withSecrets: FiscalProvider = {
  code: 'real', name: 'Proveedor X', environments: ['test', 'production'], contracts: ['default', 'own'],
  fields: [{ key: 'api_key', name: 'Clave', required: true, secret: true, options: [] }],
};
const connection = (over: Partial<FiscalConnection> = {}): FiscalConnection => ({
  id: 'x-1', provider: 'simulated', providerName: 'Simulador', environment: 'simulated', contract: 'default', status: 'draft',
  settings: { scenario: 'reject' }, hasSecrets: false, testedAt: null, testErrorCode: null, testErrorText: null, activatedAt: null, closedAt: null,
  rowVersion: 7, ...over,
});
const document = (over: Partial<FiscalDocument> = {}): FiscalDocument => ({
  id: 's-1', documentId: 'd-1', companyId: 'c-1', branchId: 'b-1', documentType: 'sales.invoice', number: 'FV-1', issuedAt: '2026-12-01T15:00:00Z',
  status: 'accepted', inContingency: false, provider: 'simulated', providerName: 'Simulador', environment: 'simulated', simulated: true, messages: [],
  errorCode: null, errorText: null, canResend: false, ...over,
});
const round = (over: Partial<FiscalRound> = {}): FiscalRound => ({
  id: 's-1', round: 1, status: 'rejected', providerName: 'Simulador', environment: 'simulated', attempts: 1, nextAttemptAt: null, failingSince: null,
  settledAt: '2026-12-01T15:00:05Z', trackingId: 'SIMULADO-1', uniqueCode: null, controlNumber: null, messages: ['SIM-01: no existe.'], errorCode: null, errorText: null,
  hasContent: true, hasReceipt: false, ...over,
});
const delivery = (over: Partial<FiscalDelivery> = {}): FiscalDelivery => ({
  id: 'e-1', status: 'sent', recipient: 'pruebas@erp.example', requestedAt: '2026-12-01T15:00:06Z', sentAt: '2026-12-01T15:00:09Z', nextAttemptAt: null,
  errorCode: null, ...over,
});
const detailOf = (shown: FiscalDocument, over: object = {}) => ({
  document: shown, rounds: [round({ status: shown.status })], deliveries: [], canDeliver: false, hasPdf: false, ...over,
});

const connectionsRoute = '/localization/fiscal/companies/c-1/connections';
const documentsRoute = '/localization/fiscal/documents';
const base: Record<string, Handler> = {
  'GET /organization/context': () => [
    200,
    {
      companies: [{ id: 'c-1', legalName: 'Empresa', baseCurrency: 'COP', isActive: true }],
      branches: [{ id: 'b-1', companyId: 'c-1', code: 'BOG', name: 'Bogotá', timeZone: 'America/Bogota', isActive: true }],
      warehouses: [],
    },
  ],
  [`GET ${documentsRoute}/providers`]: () => [200, [{ value: 'simulated', name: 'Simulador' }]],
};

describe('Conexión fiscal', () => {
  it('crea una conexión con los campos del proveedor, la prueba y solo entonces deja activarla', async () => {
    let connections: FiscalConnection[] = [];
    const sent: unknown[] = [];
    const calls = mockApi(me, {
      ...base,
      [`GET ${connectionsRoute}`]: () => [200, { providers: [simulator], connections }],
      [`POST ${connectionsRoute}`]: ({ body, key }) => {
        sent.push([body, key !== null]);
        connections = [connection()];
        return [201, connections[0]];
      },
      [`POST ${connectionsRoute}/x-1/test`]: () => {
        // El worker contesta después: aquí, antes de la siguiente lectura.
        connections = [connection({ testedAt: '2026-12-01T15:00:00Z' })];
        return [200, connection()];
      },
      [`POST ${connectionsRoute}/x-1/activate`]: () => {
        connections = [connection({ testedAt: '2026-12-01T15:00:00Z', status: 'active' })];
        return [200, connections[0]];
      },
    });
    const user = userEvent.setup();
    renderApp('/admin/fiscal-connections');

    expect(await screen.findByText(/no tiene una conexión activa/)).toBeVisible();
    await user.click(screen.getByRole('button', { name: 'Nueva conexión' }));
    await user.selectOptions(await screen.findByLabelText('Qué debe contestar'), 'Rechaza');
    await user.click(screen.getByRole('button', { name: 'Guardar' }));

    const card = await screen.findByRole('region', { name: 'Simulador' });
    expect(sent).toEqual([[{ provider: 'simulated', environment: 'simulated', contract: 'default', settings: { scenario: 'reject' }, secrets: {} }, true]]);
    expect(within(card).getByText(mark)).toBeVisible();
    expect(within(card).getByText('Rechaza')).toBeVisible();
    expect(within(card).getByRole('button', { name: 'Activar' })).toBeDisabled();

    await user.click(within(card).getByRole('button', { name: 'Probar' }));
    expect(await within(card).findByText(/salió bien/)).toBeVisible();
    await user.click(within(card).getByRole('button', { name: 'Activar' }));
    expect(await within(card).findByText('Activa')).toBeVisible();
    expect(screen.queryByText(/no tiene una conexión activa/)).toBeNull();
    expect(calls).toContain(`POST ${connectionsRoute}/x-1/activate`);
  });

  it('al editar no muestra las credenciales, y las que se dejan en blanco no se envían', async () => {
    const sent: unknown[] = [];
    const own = connection({ provider: 'real', providerName: 'Proveedor X', environment: 'production', contract: 'own', settings: {}, hasSecrets: true });
    mockApi(me, {
      ...base,
      [`GET ${connectionsRoute}`]: () => [200, { providers: [withSecrets], connections: [own] }],
      [`PUT ${connectionsRoute}/x-1`]: ({ body }) => {
        sent.push(body);
        return [200, own];
      },
    });
    const user = userEvent.setup();
    renderApp('/admin/fiscal-connections');
    const card = await screen.findByRole('region', { name: 'Proveedor X' });
    expect(within(card).getByText('Cargadas')).toBeVisible();
    expect(within(card).queryByText(mark)).toBeNull();

    await user.click(within(card).getByRole('button', { name: 'Editar' }));
    const secret = await screen.findByLabelText('Clave');
    expect(secret).toHaveAttribute('type', 'password');
    expect(secret).toHaveValue('');
    expect(screen.getByText(/Déjala en blanco para conservarla/)).toBeVisible();
    await user.click(screen.getByRole('button', { name: 'Guardar' }));
    await waitFor(() => expect(sent).toEqual([{ settings: {}, secrets: {}, rowVersion: 7 }]));
  });

  it('pide la credencial obligatoria solo con el contrato propio', async () => {
    mockApi(me, { ...base, [`GET ${connectionsRoute}`]: () => [200, { providers: [withSecrets], connections: [] }] });
    const user = userEvent.setup();
    renderApp('/admin/fiscal-connections');
    await user.click(await screen.findByRole('button', { name: 'Nueva conexión' }));

    expect(await screen.findByRole('button', { name: 'Guardar' })).toBeEnabled();
    expect(screen.queryByLabelText('Clave')).toBeNull();
    await user.selectOptions(screen.getByLabelText('Contrato'), 'Propio de la empresa');
    expect(screen.getByRole('button', { name: 'Guardar' })).toBeDisabled();
    await user.type(screen.getByLabelText('Clave'), 'x');
    expect(screen.getByRole('button', { name: 'Guardar' })).toBeEnabled();
  });

  it('sin credenciales del despliegue solo ofrece el contrato propio, y pide la clave desde el principio', async () => {
    const sent: unknown[] = [];
    mockApi(me, {
      ...base,
      [`GET ${connectionsRoute}`]: () => [200, { providers: [simulator, { ...withSecrets, contracts: ['own'] }], connections: [] }],
      [`POST ${connectionsRoute}`]: ({ body }) => {
        sent.push(body);
        return [201, connection({ provider: 'real', contract: 'own' })];
      },
    });
    const user = userEvent.setup();
    renderApp('/admin/fiscal-connections');
    await user.click(await screen.findByRole('button', { name: 'Nueva conexión' }));
    await user.selectOptions(await screen.findByLabelText('Proveedor'), 'Proveedor X');

    expect(within(screen.getByLabelText('Contrato')).getAllByRole('option').map((o) => o.textContent)).toEqual(['Propio de la empresa']);
    expect(screen.getByRole('button', { name: 'Guardar' })).toBeDisabled();
    await user.type(screen.getByLabelText('Clave'), 'x');
    await user.click(screen.getByRole('button', { name: 'Guardar' }));
    await waitFor(() => expect(sent).toEqual([{ provider: 'real', environment: 'test', contract: 'own', settings: {}, secrets: { api_key: 'x' } }]));
  });

  it('después de corregir los datos de una prueba fallida deja volver a probar', async () => {
    let stored = connection();
    mockApi(me, {
      ...base,
      [`GET ${connectionsRoute}`]: () => [200, { providers: [simulator], connections: [stored] }],
      [`POST ${connectionsRoute}/x-1/test`]: () => {
        const before = stored;
        stored = connection({ testedAt: '2026-12-01T15:00:00Z', testErrorCode: 'localization.xx.bad', testErrorText: 'La clave venció.' });
        return [200, before];
      },
      [`PUT ${connectionsRoute}/x-1`]: () => {
        // Guardar borra el resultado: vuelve a quedar como antes de la primera prueba.
        stored = connection();
        return [200, stored];
      },
    });
    const user = userEvent.setup();
    renderApp('/admin/fiscal-connections');
    const card = await screen.findByRole('region', { name: 'Simulador' });
    await user.click(within(card).getByRole('button', { name: 'Probar' }));
    expect(await within(card).findByText(/falló: La clave venció\./)).toBeVisible();

    await user.click(within(card).getByRole('button', { name: 'Editar' }));
    await user.click(await screen.findByRole('button', { name: 'Guardar' }));

    expect(await within(card).findByText('Falta probarla con estos datos.')).toBeVisible();
    expect(within(card).getByRole('button', { name: 'Probar' })).toBeEnabled();
  });

  it('dice por qué falló la prueba, y quien solo consulta no ve acciones', async () => {
    mockApi({ ...me, permissions: [permissions.connectionRead] }, {
      ...base,
      [`GET ${connectionsRoute}`]: () => [
        200,
        { providers: [], connections: [connection({ testedAt: '2026-12-01T15:00:00Z', testErrorCode: 'localization.xx.bad', testErrorText: 'La clave venció.' })] },
      ],
    });
    renderApp('/admin/fiscal-connections');

    expect(await screen.findByText(/falló: La clave venció\./)).toBeVisible();
    expect(screen.getByText(/No hay ningún proveedor disponible/)).toBeVisible();
    for (const name of ['Nueva conexión', 'Editar', 'Probar', 'Activar', 'Cerrar']) expect(screen.queryByRole('button', { name })).toBeNull();
  });
});

describe('Bandeja de documentos electrónicos', () => {
  it('muestra el estado, el motivo y la marca de simulado, y filtra por estado, proveedor y ambiente', async () => {
    const calls = mockApi(me, {
      ...base,
      [`GET ${documentsRoute}`]: () => [
        200,
        {
          items: [
            document(),
            document({ id: 's-2', number: 'FV-2', status: 'rejected', messages: ['SIM-01: no existe.'], canResend: true }),
            document({ id: 's-3', number: 'FV-3', status: 'queued', inContingency: true }),
            document({
              id: 's-4', number: 'FV-4', status: 'blocked', provider: null, providerName: null, environment: null, simulated: false,
              errorCode: 'localization.fiscal.connection_required',
            }),
          ],
          nextCursor: null,
        },
      ],
    });
    const user = userEvent.setup();
    renderApp('/fiscal/documents');

    // Al saber la empresa, la lista se vuelve a pedir solo con lo suyo.
    await waitFor(() => expect(calls.some((c) => c.includes('companyId=c-1'))).toBe(true));
    const row = async (number: string) => within((await screen.findByRole('button', { name: number })).closest('tr')!);
    expect((await row('FV-1')).getByText('Validado')).toBeVisible();
    expect((await row('FV-1')).getByText(mark)).toBeVisible();
    expect((await row('FV-2')).getByText('SIM-01: no existe.')).toBeVisible();
    expect((await row('FV-3')).getByText('En contingencia')).toBeVisible();
    expect((await row('FV-4')).getByText('La empresa no tiene una conexión fiscal activa.')).toBeVisible();
    expect((await row('FV-4')).queryByText(mark)).toBeNull();

    await user.selectOptions(screen.getByLabelText('Estado fiscal'), 'En contingencia');
    await user.selectOptions(screen.getByLabelText('Proveedor'), 'Simulador');
    await user.selectOptions(screen.getByLabelText('Ambiente'), 'Simulado');
    await waitFor(() => {
      const last = calls.filter((c) => c.startsWith(`GET ${documentsRoute}?`)).at(-1)!;
      for (const part of ['companyId=c-1', 'status=contingency', 'provider=simulated', 'environment=simulated']) expect(last).toContain(part);
    });
  });

  it('reenvía un rechazado desde su detalle, que enseña cada envío', async () => {
    let status = 'rejected';
    const sent: boolean[] = [];
    const detail = () => detailOf(document({ status, canResend: status === 'rejected' }));
    mockApi(me, {
      ...base,
      [`GET ${documentsRoute}`]: () => [200, { items: [document({ status })], nextCursor: null }],
      [`GET ${documentsRoute}/s-1`]: () => [200, detail()],
      [`POST ${documentsRoute}/s-1/resend`]: ({ key }) => {
        sent.push(key !== null);
        status = 'accepted';
        return [200, detail()];
      },
    });
    const user = userEvent.setup();
    renderApp('/fiscal/documents');
    await user.click(await screen.findByRole('button', { name: 'FV-1' }));

    const dialog = within(await screen.findByRole('dialog'));
    expect(await dialog.findByText('Envío 1')).toBeVisible();
    expect(dialog.getByText('SIMULADO-1')).toBeVisible();
    expect(dialog.getByRole('button', { name: 'Descargar lo enviado' })).toBeVisible();
    await user.click(dialog.getByRole('button', { name: 'Reenviar' }));
    await waitFor(() => expect(dialog.queryByRole('button', { name: 'Reenviar' })).toBeNull());
    expect(sent).toEqual([true]);
  });

  it('si no se puede reenviar, explica por qué', async () => {
    const routes: Record<string, Handler> = {
      ...base,
      [`GET ${documentsRoute}`]: () => [200, { items: [document({ status: 'uncertain', canResend: true })], nextCursor: null }],
      [`GET ${documentsRoute}/s-1`]: () => [200, detailOf(document({ status: 'uncertain', canResend: true }))],
      [`POST ${documentsRoute}/s-1/resend`]: () => problem(409, 'localization.fiscal.transmission_in_progress'),
    };
    mockApi(me, routes);
    const user = userEvent.setup();
    renderApp('/fiscal/documents');
    await user.click(await screen.findByRole('button', { name: 'FV-1' }));
    await user.click(await screen.findByRole('button', { name: 'Reenviar' }));
    expect(await screen.findByText(/aún no hay respuesta/)).toBeVisible();
  });

  it('sin permiso para reenviar no muestra el botón', async () => {
    mockApi({ ...me, permissions: [permissions.documentRead] }, {
      ...base,
      [`GET ${documentsRoute}`]: () => [200, { items: [document({ status: 'rejected', canResend: true })], nextCursor: null }],
      [`GET ${documentsRoute}/s-1`]: () => [200, detailOf(document({ status: 'rejected', canResend: true }))],
    });
    const user = userEvent.setup();
    renderApp('/fiscal/documents');
    await user.click(await screen.findByRole('button', { name: 'FV-1' }));
    expect(await screen.findByText('Envío 1')).toBeVisible();
    expect(screen.queryByRole('button', { name: 'Reenviar' })).toBeNull();
  });

  it('de un validado enseña a quién se le envió, sus archivos y lo envía otra vez', async () => {
    const sent: boolean[] = [];
    let deliveries = [delivery()];
    const detail = () => detailOf(document(), { rounds: [round({ status: 'accepted', hasReceipt: true })], deliveries, canDeliver: true, hasPdf: true });
    mockApi(me, {
      ...base,
      [`GET ${documentsRoute}`]: () => [200, { items: [document()], nextCursor: null }],
      [`GET ${documentsRoute}/s-1`]: () => [200, detail()],
      [`POST ${documentsRoute}/s-1/deliver`]: ({ key }) => {
        sent.push(key !== null);
        deliveries = [delivery({ id: 'e-2', status: 'queued', recipient: null, sentAt: null }), delivery()];
        return [200, detail()];
      },
    });
    const user = userEvent.setup();
    renderApp('/fiscal/documents');
    await user.click(await screen.findByRole('button', { name: 'FV-1' }));

    const card = within(await screen.findByRole('region', { name: 'Correo al cliente' }));
    expect(card.getByText('Enviado')).toBeVisible();
    expect(card.getByText('pruebas@erp.example')).toBeVisible();
    for (const name of ['Descargar el PDF', 'Descargar el XML', 'Descargar lo enviado']) expect(screen.getByRole('button', { name })).toBeVisible();
    await user.click(card.getByRole('button', { name: 'Enviar otra vez' }));
    expect(await card.findByText('Por enviar')).toBeVisible();
    expect(sent).toEqual([true]);
  });

  it('dice por qué no se le pudo enviar al cliente, y solo deja enviarlo a quien tiene permiso', async () => {
    mockApi({ ...me, permissions: [permissions.documentRead] }, {
      ...base,
      [`GET ${documentsRoute}`]: () => [200, { items: [document()], nextCursor: null }],
      [`GET ${documentsRoute}/s-1`]: () => [
        200,
        detailOf(document(), {
          canDeliver: true,
          deliveries: [
            delivery({ id: 'e-3', status: 'queued', recipient: null, sentAt: null, errorCode: 'mail.unavailable', nextAttemptAt: '2026-12-01T16:00:00Z' }),
            delivery({ id: 'e-2', status: 'no_recipient', recipient: null, sentAt: null, errorCode: 'localization.fiscal.recipient_missing' }),
          ],
        }),
      ],
    });
    const user = userEvent.setup();
    renderApp('/fiscal/documents');
    await user.click(await screen.findByRole('button', { name: 'FV-1' }));

    const card = within(await screen.findByRole('region', { name: 'Correo al cliente' }));
    expect(card.getByText('El servidor de correo no está disponible.')).toBeVisible();
    expect(card.getByText(/Se intentará otra vez/)).toBeVisible();
    expect(card.getByText(/no tiene un contacto activo con correo/)).toBeVisible();
    expect(card.queryByRole('button', { name: /Enviar/ })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Descargar el PDF' })).toBeNull();
  });

  it('lo recién emitido aparece sin recargar la página', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
    try {
      let registered = false;
      mockApi(me, { ...base, [`GET ${documentsRoute}`]: () => [200, { items: registered ? [document()] : [], nextCursor: null, hasMore: false }] });
      renderApp('/fiscal/documents');
      expect(await screen.findByText('Aún no hay registros.')).toBeVisible();

      registered = true;
      await vi.advanceTimersByTimeAsync(INBOX_REFRESH_MS);

      expect(await screen.findByRole('button', { name: 'FV-1' })).toBeVisible();
    } finally {
      vi.useRealTimers();
    }
  });

  it('se abre filtrada desde la dirección e ignora lo que no conoce', () => {
    expect(toFiscalDocumentsSearch({ number: ' FV-1 ', status: 'rejected', other: 1 })).toEqual({ number: 'FV-1', status: 'rejected' });
    expect(toFiscalDocumentsSearch({ number: 5, status: 'x' })).toEqual({});
  });
});

describe('Calendario fiscal y reportes legales', () => {
  const today = new Intl.DateTimeFormat('sv-SE', { timeZone: 'America/Bogota' }).format(new Date());
  const deadline = { obligation: 'co.vat', name: 'IVA (bimestral)', periodStart: '2026-11-01', periodEnd: '2026-12-31' };

  it('muestra cada vencimiento con los días que faltan y destaca los que ya se avisan', async () => {
    const calls = mockApi(me, {
      ...base,
      'GET /localization/companies/c-1/fiscal-calendar': () => [
        200,
        {
          today,
          items: [
            { ...deadline, dueDate: '2027-01-10', daysLeft: -1, alert: false },
            { ...deadline, dueDate: '2027-01-11', daysLeft: 0, alert: true },
            { ...deadline, dueDate: '2027-01-12', daysLeft: 1, alert: true },
            { ...deadline, dueDate: '2027-03-12', daysLeft: 60, alert: false },
          ],
        },
      ],
    });
    renderApp('/fiscal/calendar');

    expect(await screen.findByText('Venció hace 1 día')).toBeVisible();
    expect(screen.getByText('Vence hoy')).toBeVisible();
    expect(screen.getByText('Falta 1 día')).toBeVisible();
    expect(screen.getByText('Faltan 60 días')).toBeVisible();
    expect(screen.getAllByText('IVA (bimestral)')).toHaveLength(4);
    expect(calls.some((c) => c.includes(`/fiscal-calendar?from=${today}&to=`))).toBe(true);
  });

  it('pide el año en un reporte anual y dos fechas en los demás, y muestra por qué no se pudo', async () => {
    const year = Number(today.slice(0, 4));
    const reportsRoute = 'GET /localization/companies/c-1/legal-reports';
    const formats = [{ code: 'detail', name: 'Detalle', year: null, version: 1 }, { code: 'summary', name: 'Resumen', year: null, version: 1 }];
    const calls = mockApi(me, {
      ...base,
      [reportsRoute]: ({ url }) => [
        200,
        [
          {
            code: 'co.exogenous', name: 'Información exógena', period: 'year',
            formats: url.searchParams.get('year') === String(year) ? [{ code: 'a', name: 'Pagos', year, version: 3 }] : [],
          },
          { code: 'co.withholdings', name: 'Retenciones', period: 'range', formats },
        ],
      ],
      [`${reportsRoute}/co.exogenous/file`]: () =>
        problem(400, 'localization.report.value_unmapped', { args: { column: 'Concepto', value: 'x', document: 'FC-9' } }),
      [`${reportsRoute}/co.withholdings/file`]: () => problem(400, 'localization.report.period_too_long'),
    });
    const user = userEvent.setup();
    renderApp('/fiscal/reports');

    expect(await screen.findByRole('option', { name: 'Pagos (versión 3)' })).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Descargar' }));
    expect(await screen.findByText(/FC-9.*«Concepto»: x/)).toBeVisible();
    expect(calls.some((c) => c.includes(`/co.exogenous/file?year=${year}&format=a`))).toBe(true);

    await user.selectOptions(screen.getByLabelText('Año'), String(year - 1));
    expect(await screen.findByText(`Este reporte no tiene formatos para ${year - 1}.`)).toBeVisible();
    expect(screen.getByRole('button', { name: 'Descargar' })).toBeDisabled();

    await user.selectOptions(screen.getByLabelText('Reporte'), 'Retenciones');
    await user.selectOptions(screen.getByLabelText('Formato'), 'Resumen');
    expect(screen.queryByLabelText('Año')).toBeNull();
    await waitFor(() => expect(screen.getByRole('button', { name: 'Descargar' })).toBeEnabled());
    await user.click(screen.getByRole('button', { name: 'Descargar' }));
    expect(await screen.findByText('El periodo no puede pasar de un año.')).toBeVisible();
    expect(calls.some((c) => c.includes(`/co.withholdings/file?from=${today.slice(0, 7)}-01&to=${today}&format=summary`))).toBe(true);
  });
});
