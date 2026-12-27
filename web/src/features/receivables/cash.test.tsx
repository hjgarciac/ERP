import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { permissions } from './api';
import type { CashRegister, CashSession, CashSessionSummary } from './cash';
import type { CurrentIdentity } from '@/shared/auth/me';
import { mockApi, problem, renderApp, type Handler } from '@/test/app';
import { toastStore } from '@/shared/ui/toast-store';

const toasts = () => toastStore.get().map((x) => x.title);

const me: CurrentIdentity = {
  userId: 'sub-1', tenantId: 't-1', username: 'caja@example.com', email: 'caja@example.com', displayName: 'Caja', language: 'es-CO',
  timeZone: 'America/Bogota', permissions: [...Object.values(permissions), 'currencies.rates.read'], modules: ['receivables'], features: [], flags: [],
};

const register = (over: Partial<CashRegister>): CashRegister => ({
  id: 'r-1', companyId: 'c-1', branchId: 'b-1', code: 'C1', name: 'Mostrador', isActive: true, inUse: false, rowVersion: 7, ...over,
});
const summary = (over: Partial<CashSessionSummary> = {}): CashSessionSummary => ({
  id: 's-1', registerId: 'r-1', registerCode: 'C1', registerName: 'Mostrador', companyId: 'c-1', branchId: 'b-1', cashierId: 'sub-1', cashierName: 'Caja',
  openedOn: '2026-12-26', openedAt: '2026-12-26T13:00:00Z', closedAt: null, status: 'open', ...over,
});
const opening = { id: 'm-1', kind: 'opening', concept: 'opening', currency: 'COP', amount: '100000', note: null };
const session = (over: Partial<CashSession> = {}): CashSession => ({
  session: summary(), movements: [opening], counts: [], collected: [], closingNote: null, reviewedBy: null, reviewerName: null, reviewedAt: null, reviewNote: null, ...over,
});
const short = session({
  session: summary({ status: 'pending_review', closedAt: '2026-12-26T22:00:00Z', cashierId: 'sub-2', cashierName: 'Luis' }),
  counts: [
    { currency: 'COP', expected: '150000', counted: '149000', difference: '-1000', differenceBase: '-1000' },
    { currency: 'USD', expected: '10', counted: '12', difference: '2', differenceBase: '8000' },
  ],
  collected: [{ method: 'cash', currency: 'COP', amount: '50000', receipts: 3 }],
  closingNote: 'Di mal un cambio',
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
  'GET /currencies/rate-types': () => [200, { items: [], sources: [], currencies: ['COP', 'USD'] }],
  'GET /receivables/cash-registers': () => [200, { items: [register({}), register({ id: 'r-2', code: 'C2', name: 'Bodega', inUse: true })], nextCursor: null }],
  'GET /receivables/cash-sessions': () => [200, { items: [short.session], nextCursor: null }],
  'GET /receivables/cash-sessions/current': () => [204],
};

describe('Mi caja', () => {
  it('sin turno (204) abre uno con su base por moneda; una caja en uso no se puede elegir', async () => {
    let current: CashSession | null = null;
    const sent: unknown[] = [];
    const calls = mockApi(me, {
      ...base,
      'GET /receivables/cash-sessions/current': () => (current ? [200, current] : [204]),
      'POST /receivables/cash-sessions': ({ body, key }) => {
        sent.push([body, key !== null]);
        current = session();
        return [201, current];
      },
    });
    const user = userEvent.setup();
    renderApp('/receivables/cash');

    const select = await screen.findByLabelText('Caja');
    expect(within(select).getByRole('option', { name: /C2 .*en uso/ })).toBeDisabled();
    expect(calls.some((c) => c.startsWith('GET /receivables/cash-registers?') && c.includes('active=true') && c.includes('branchId=b-1'))).toBe(true);
    const submit = screen.getByRole('button', { name: 'Abrir turno' });
    expect(submit).toBeDisabled();
    await user.selectOptions(select, 'r-1');
    await user.type(screen.getByLabelText('Valor'), '100000,50');
    expect(screen.getByText(/Se registra .*100\.000,50/)).toBeVisible();
    await user.click(screen.getByRole('button', { name: 'Agregar otra moneda' }));
    // USD queda en blanco: no hay base en dólares.
    await user.click(submit);

    expect(await screen.findByRole('button', { name: 'Contar y cerrar' })).toBeVisible();
    expect(sent).toEqual([[{ registerId: 'r-1', opening: [{ currency: 'COP', amount: '100000.50' }] }, true]]);
  });

  it('si otra persona se adelanta, lo dice y vuelve a leer las cajas', async () => {
    const calls = mockApi(me, { ...base, 'POST /receivables/cash-sessions': () => problem(409, 'receivables.cash_session.register_busy') });
    const user = userEvent.setup();
    renderApp('/receivables/cash');
    await user.selectOptions(await screen.findByLabelText('Caja'), 'r-1');
    const reads = () => calls.filter((c) => c.startsWith('GET /receivables/cash-registers?')).length;
    const before = reads();
    await user.click(screen.getByRole('button', { name: 'Abrir turno' }));
    expect(await screen.findByRole('alert')).toBeVisible();
    await waitFor(() => expect(reads()).toBeGreaterThan(before));
  });

  it('registra una salida con su explicación', async () => {
    const sent: unknown[] = [];
    mockApi(me, {
      ...base,
      'GET /receivables/cash-sessions/current': () => [200, session()],
      'POST /receivables/cash-sessions/s-1/movements': ({ body }) => {
        sent.push(body);
        return [200, session()];
      },
    });
    const user = userEvent.setup();
    renderApp('/receivables/cash');
    await user.click(await screen.findByRole('button', { name: 'Registrar salida' }));
    const dialog = within(await screen.findByRole('dialog'));
    await user.selectOptions(dialog.getByLabelText('Concepto'), 'Consignación al banco');
    await user.type(dialog.getByLabelText('Valor'), '50000');
    expect(dialog.getByRole('button', { name: 'Registrar salida' })).toBeDisabled();
    await user.type(dialog.getByLabelText('Explicación'), 'Consignación de la mañana');
    await user.click(dialog.getByRole('button', { name: 'Registrar salida' }));
    await waitFor(() => expect(toasts()).toContain('Salida registrada.'));
    expect(sent).toEqual([{ kind: 'out', concept: 'bank_deposit', currency: 'COP', amount: '50000', note: 'Consignación de la mañana' }]);
  });

  it('el conteo es a ciegas y se confirma antes de cerrar; el arqueo aparece solo después', async () => {
    let open = true;
    const sent: unknown[] = [];
    mockApi(me, {
      ...base,
      'GET /receivables/cash-sessions/current': () => (open ? [200, session()] : [204]),
      'POST /receivables/cash-sessions/s-1/close': ({ body }) => {
        sent.push(body);
        open = false;
        return [200, { ...short, session: { ...short.session, cashierId: 'sub-1' } }];
      },
    });
    const user = userEvent.setup();
    renderApp('/receivables/cash');
    await user.click(await screen.findByRole('button', { name: 'Contar y cerrar' }));
    const next = screen.getByRole('button', { name: 'Continuar' });
    expect(next).toBeDisabled();
    await user.type(screen.getByLabelText('Valor'), '149.000,5');
    expect(next).toBeDisabled();
    await user.clear(screen.getByLabelText('Valor'));
    await user.type(screen.getByLabelText('Valor'), '0');
    await user.click(next);
    await user.click(screen.getByRole('button', { name: 'Corregir' }));
    // Lo contado sigue ahí.
    expect(screen.getByLabelText('Valor')).toHaveValue('0');
    await user.clear(screen.getByLabelText('Valor'));
    await user.type(screen.getByLabelText('Valor'), '149000');
    await user.click(screen.getByRole('button', { name: 'Continuar' }));
    expect(screen.queryByText('Esperado')).toBeNull();
    expect(sent).toEqual([]);
    await user.click(screen.getByRole('button', { name: 'Cerrar turno' }));

    expect(await screen.findByText('Turno cerrado')).toBeVisible();
    expect(sent).toEqual([{ counts: [{ currency: 'COP', amount: '149000' }], note: null }]);
    expect(screen.getByText(/Falta .*1\.000/)).toBeVisible();
    expect(screen.getByText('Hay una diferencia: otra persona la revisará.')).toBeVisible();
    await user.click(screen.getByRole('button', { name: 'Listo' }));
    expect(await screen.findByRole('button', { name: 'Abrir turno' })).toBeVisible();
  });
});

describe('Turnos de caja', () => {
  it('muestra el arqueo por moneda y registra la revisión', async () => {
    const sent: unknown[] = [];
    const calls = mockApi(me, {
      ...base,
      'GET /receivables/cash-sessions/s-1': () => [200, short],
      'POST /receivables/cash-sessions/s-1/review': ({ body }) => {
        sent.push(body);
        return [200, short];
      },
    });
    const user = userEvent.setup();
    renderApp('/receivables/cash-sessions');
    await user.click(await screen.findByRole('button', { name: 'C1 · Mostrador' }));

    const dialog = within(await screen.findByRole('dialog'));
    const count = within(await dialog.findByRole('table', { name: 'Arqueo' }));
    expect(count.getByText(/Falta .*1\.000/)).toBeVisible();
    // La diferencia en otra moneda también se ve en la de la empresa.
    expect(within(count.getByRole('rowheader', { name: 'USD' }).closest('tr')!).getByText(/= .*8\.000/)).toBeVisible();
    expect(within(dialog.getByRole('table', { name: 'Cobrado en el turno' })).getByText('Efectivo')).toBeVisible();
    expect(dialog.getByText('Di mal un cambio')).toBeVisible();
    await user.type(dialog.getByLabelText('Conclusión'), 'Error de cambio');
    await user.click(dialog.getByRole('button', { name: 'Dar por revisado' }));
    await waitFor(() => expect(toasts()).toContain('Diferencia revisada.'));
    expect(sent).toEqual([{ note: 'Error de cambio' }]);

    await user.selectOptions(screen.getByLabelText('Estado'), 'Por revisar');
    await waitFor(() => expect(calls.some((c) => c.startsWith('GET /receivables/cash-sessions?') && c.includes('status=pending_review'))).toBe(true));
  });

  it('no ofrece revisar el turno propio, ni a quien no tiene el permiso', async () => {
    mockApi(me, { ...base, 'GET /receivables/cash-sessions/s-1': () => [200, { ...short, session: { ...short.session, cashierId: 'sub-1' } }] });
    const user = userEvent.setup();
    renderApp('/receivables/cash-sessions');
    await user.click(await screen.findByRole('button', { name: 'C1 · Mostrador' }));
    expect(await screen.findByText('Este turno es tuyo: la diferencia la debe revisar otra persona.')).toBeVisible();
    expect(screen.queryByLabelText('Conclusión')).toBeNull();
  });

  it('sin el permiso de revisar solo se consulta', async () => {
    mockApi(
      { ...me, permissions: me.permissions.filter((p) => p !== permissions.cashSessionReview) },
      { ...base, 'GET /receivables/cash-sessions/s-1': () => [200, short] },
    );
    const user = userEvent.setup();
    renderApp('/receivables/cash-sessions');
    await user.click(await screen.findByRole('button', { name: 'C1 · Mostrador' }));
    expect(await screen.findByRole('table', { name: 'Arqueo' })).toBeVisible();
    expect(screen.queryByLabelText('Conclusión')).toBeNull();
  });
});

describe('Cajas', () => {
  it('crea una en la sucursal activa y edita otra con la versión que se vio', async () => {
    const sent: unknown[] = [];
    mockApi(me, {
      ...base,
      'POST /receivables/cash-registers': ({ body }) => {
        sent.push(body);
        return [201, register({ id: 'r-3', code: 'C3', name: 'Domicilios' })];
      },
      'PUT /receivables/cash-registers/r-1': ({ body }) => {
        sent.push(body);
        return [200, register({ name: 'Principal' })];
      },
    });
    const user = userEvent.setup();
    renderApp('/receivables/cash-registers');
    await user.click(await screen.findByRole('button', { name: 'Nueva caja' }));
    await user.type(screen.getByLabelText('Código'), 'C3');
    await user.type(screen.getByLabelText('Nombre'), 'Domicilios');
    await user.click(screen.getByRole('button', { name: 'Guardar' }));
    await waitFor(() => expect(toasts()).toContain('Domicilios guardada.'));

    await user.click(await screen.findByRole('button', { name: 'Editar Mostrador' }));
    await user.clear(screen.getByLabelText('Nombre'));
    await user.type(screen.getByLabelText('Nombre'), 'Principal');
    await user.click(screen.getByRole('button', { name: 'Guardar' }));
    await waitFor(() => expect(toasts()).toContain('Principal guardada.'));
    expect(sent).toEqual([
      { branchId: 'b-1', code: 'C3', name: 'Domicilios', isActive: true },
      { code: 'C1', name: 'Principal', isActive: true, rowVersion: 7 },
    ]);
  });

  it('con un turno abierto no se puede desactivar', async () => {
    mockApi(me, base);
    const user = userEvent.setup();
    renderApp('/receivables/cash-registers');
    await user.click(await screen.findByRole('button', { name: 'Editar Bodega' }));
    expect(screen.getByRole('checkbox', { name: 'Activa' })).toBeDisabled();
  });
});
