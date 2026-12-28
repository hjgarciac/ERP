import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { permissions, type CommissionRate } from './api';
import { permissions as partiesPermissions } from '@/features/parties/api';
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
  permissions: [permissions.commissionRead, permissions.commissionManage, partiesPermissions.read],
  modules: ['sales', 'parties'],
  features: [],
  flags: [],
};

const slow = { timeout: 5000 };
const route = '/sales/companies/c-1/commission-rates';
const rate = (id: string, percent: string, extra: Partial<CommissionRate> = {}): CommissionRate => ({
  id, salespersonId: null, salespersonName: null, percent, validFrom: '2020-01-01', validTo: null, isVoided: false, rowVersion: 7, ...extra,
});
const general = rate('r-1', '5.000000');
const own = rate('r-2', '7.500000', { salespersonId: 'v-1', salespersonName: 'Luis Rojas' });

const routes = (extra: Record<string, Handler> = {}): Record<string, Handler> => ({
  'GET /organization/context': () => [
    200,
    {
      companies: [{ id: 'c-1', legalName: 'Empresa', baseCurrency: 'COP', isActive: true }],
      branches: [{ id: 'b-1', companyId: 'c-1', code: 'BOG', name: 'Bogotá', timeZone: 'America/Bogota', isActive: true }],
      warehouses: [],
    },
  ],
  'GET /parties': () => [200, { items: [{ id: 'v-1', displayName: 'Luis Rojas', idNumber: '800200' }], nextCursor: null }],
  [`GET ${route}`]: () => [200, { items: [own, general], nextCursor: null }],
  ...extra,
});

describe('Porcentajes de comisión', () => {
  it('muestra el general y los propios que rigen, y el historial solo si se pide', async () => {
    const calls = mockApi(me, routes());
    renderApp('/sales/commissions');

    expect(await screen.findByRole('row', { name: /Luis Rojas.*7,5 %.*Vigente/ }, slow)).toBeVisible();
    expect(screen.getByRole('row', { name: /Todos \(general\).*5 %/ })).toBeVisible();
    const sent = () => calls.filter((c) => c.startsWith(`GET ${route}?`)).map((c) => new URLSearchParams(c.split('?')[1]));
    expect(sent().at(-1)!.get('endsFrom')).toMatch(/^\d{4}-\d\d-\d\d$/);

    await userEvent.click(screen.getByRole('checkbox', { name: /terminados/ }));
    await waitFor(() => expect(sent().at(-1)!.has('endsFrom')).toBe(false));
  });

  it('registra el general sin pedir vendedor', async () => {
    let body: unknown;
    mockApi(me, routes({ [`POST ${route}`]: (request) => { body = request.body; return request.key ? [200, general] : [400]; } }));
    renderApp('/sales/commissions');
    const user = userEvent.setup();
    await screen.findByRole('row', { name: /Luis Rojas/ }, slow);
    await user.click(screen.getByRole('button', { name: 'Registrar porcentaje' }));
    const dialog = await screen.findByRole('dialog');
    expect(within(dialog).getByRole('button', { name: 'Guardar' })).toBeDisabled();
    await user.type(within(dialog).getByLabelText('Porcentaje'), '4.25');
    await user.click(within(dialog).getByRole('button', { name: 'Guardar' }));

    await waitFor(() => expect(body).toMatchObject({ salespersonId: null, percent: '4.25', validTo: null }));
  });

  it('exige elegir el vendedor para uno propio, y muestra en el formulario por qué se rechazó', async () => {
    let body: unknown;
    mockApi(me, routes({ [`POST ${route}`]: (request) => { body = request.body; return problem(409, 'sales.commission.validity_overlap'); } }));
    renderApp('/sales/commissions');
    const user = userEvent.setup();
    await screen.findByRole('row', { name: /Luis Rojas/ }, slow);
    await user.click(screen.getByRole('button', { name: 'Registrar porcentaje' }));
    const dialog = await screen.findByRole('dialog');
    await user.type(within(dialog).getByLabelText('Porcentaje'), '9');
    await user.selectOptions(within(dialog).getByLabelText('Se aplica a'), 'own');
    expect(within(dialog).getByRole('button', { name: 'Guardar' })).toBeDisabled();
    await within(dialog).findByRole('option', { name: /Luis Rojas/ });
    await user.selectOptions(within(dialog).getByLabelText('Vendedor'), 'v-1');
    await user.click(within(dialog).getByRole('button', { name: 'Guardar' }));

    expect(await within(dialog).findByText(/Ya hay un porcentaje para esas fechas/)).toBeVisible();
    expect(body).toMatchObject({ salespersonId: 'v-1', percent: '9' });
  });

  it('cambia el fin con la versión leída y anula tras confirmar', async () => {
    let body: unknown;
    const calls = mockApi(
      me,
      routes({
        [`PUT ${route}/r-2`]: (request) => { body = request.body; return [200, own]; },
        [`DELETE ${route}/r-1`]: ({ key }) => (key ? [204] : [400]),
      }),
    );
    renderApp('/sales/commissions');
    const user = userEvent.setup();
    await user.click(await screen.findByRole('button', { name: /Cambiar el fin del porcentaje de Luis Rojas/ }, slow));
    await user.type(within(await screen.findByRole('dialog')).getByLabelText('Rige hasta'), '2099-12-31');
    await user.click(screen.getByRole('button', { name: 'Guardar' }));
    await waitFor(() => expect(body).toEqual({ validTo: '2099-12-31', rowVersion: 7 }));

    await user.click(await screen.findByRole('button', { name: /Anular el porcentaje de Todos/ }));
    expect(calls).not.toContain(`DELETE ${route}/r-1`);
    await user.click(within(await screen.findByRole('dialog')).getByRole('button', { name: 'Anular' }));
    await waitFor(() => expect(calls).toContain(`DELETE ${route}/r-1`));
  });

  it('quien solo consulta no ve cómo cambiarlos', async () => {
    mockApi({ ...me, permissions: [permissions.commissionRead] }, routes());
    renderApp('/sales/commissions');
    expect(await screen.findByRole('row', { name: /Luis Rojas/ }, slow)).toBeVisible();
    expect(screen.queryByRole('button', { name: /Registrar|Anular|Cambiar el fin/ })).toBeNull();
  });

  it('sin el permiso no se abre ni se piden', async () => {
    const calls = mockApi({ ...me, permissions: [permissions.invoiceRead, permissions.invoiceCreate] }, routes());
    renderApp('/sales/commissions');
    expect(await screen.findByText(/No tienes acceso a esta pantalla/, {}, slow)).toBeVisible();
    expect(calls.some((c) => c.includes('commission'))).toBe(false);
  });
});
