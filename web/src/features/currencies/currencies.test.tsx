import { fireEvent, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import type { ExchangeRate } from './api';
import { ticksBetween } from './ticks';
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
  permissions: ['currencies.settings.read', 'currencies.settings.manage', 'currencies.rates.read', 'currencies.rates.manage'],
  modules: ['currencies'],
  features: ['multi_currency'],
  flags: [],
};

const rate = (extra: Partial<ExchangeRate> = {}): ExchangeRate => ({
  id: 'r-1',
  from: 'USD',
  to: 'VES',
  rateType: 'official',
  valueDate: '2026-03-02',
  valueTime: '00:00:00',
  rate: '935.4819000000',
  source: 'manual',
  providerCode: null,
  status: 'current',
  reason: null,
  createdAt: '2026-03-02T15:00:00Z',
  createdBy: 'Ana Pérez',
  ...extra,
});

const rates = [rate({ id: 'r-2', valueDate: '2026-03-03', valueTime: '14:30:00', rate: '940.1234567891' }), rate()];

const routes = (extra: Record<string, Handler> = {}): Record<string, Handler> => ({
  'GET /currencies/rate-types': () => [
    200,
    {
      items: [{ code: 'official', name: null, providerCode: null, rowVersion: null }],
      providers: ['simulated'],
      currencies: ['USD', 'VES'],
    },
  ],
  'GET /currencies/rates': () => [200, { items: rates, nextCursor: null }],
  'GET /currencies': () => [
    200,
    {
      items: [{ code: 'USD', decimalPlaces: 2, rounding: 'half_up', isActive: true, rowVersion: 4 }],
      catalog: [
        { code: 'JPY', decimalPlaces: 0 },
        { code: 'USD', decimalPlaces: 2 },
      ],
    },
  ],
  ...extra,
});

describe('tasas de cambio', () => {
  it('muestra las tasas con todos sus decimales en la tabla y en el gráfico', async () => {
    mockApi(me, routes());
    renderApp('/admin/exchange-rates');

    const chart = await screen.findByRole('img', { name: /USD\/VES · Oficial: 2 tasas/ }, { timeout: 5000 });
    const table = await screen.findByRole('table', { name: 'Tasas de cambio' });
    expect(await within(table).findByText('940,1234567891')).toBeInTheDocument();
    expect(within(table).getByText('935,4819')).toBeInTheDocument();

    fireEvent.keyDown(chart, { key: 'ArrowRight' });
    fireEvent.keyDown(chart, { key: 'ArrowLeft' });
    fireEvent.keyDown(chart, { key: 'ArrowLeft' });
    expect(screen.getAllByText('935,4819')).toHaveLength(2);
  });

  it('registra una tasa enviando el texto exacto que se escribió', async () => {
    const sent: unknown[] = [];
    mockApi(
      me,
      routes({
        'POST /currencies/rates': ({ body }) => {
          sent.push(body);
          return sent.length === 1 ? problem(409, 'currencies.rate.already_exists') : [201, rate()];
        },
      }),
    );
    renderApp('/admin/exchange-rates');
    const user = userEvent.setup();

    await user.click(await screen.findByRole('button', { name: 'Registrar tasa' }, { timeout: 5000 }));
    const dialog = screen.getByRole('dialog');
    fireEvent.change(within(dialog).getByLabelText('Fecha'), { target: { value: '2026-03-04' } });
    await user.type(within(dialog).getByLabelText('Tasa'), '935.4819000001');
    await user.click(within(dialog).getByRole('button', { name: 'Guardar' }));
    expect(await within(dialog).findByRole('alert')).toHaveTextContent('Ya hay una tasa para esa fecha y hora.');
    await user.click(within(dialog).getByRole('button', { name: 'Guardar' }));

    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    expect(sent[1]).toEqual({
      from: 'USD',
      to: 'VES',
      rateType: 'official',
      valueDate: '2026-03-04',
      valueTime: '00:00:00',
      rate: '935.4819000001',
    });
  });

  it('explica qué líneas del archivo fallan y no deja importarlo', async () => {
    const calls = mockApi(
      me,
      routes({
        'POST /currencies/rates/import': ({ body }) => {
          expect(body).toEqual({ content: 'malo', decimalSeparator: ',', dryRun: true });
          return [
            200,
            {
              saved: false,
              created: 0,
              unchanged: 0,
              errors: [{ line: 3, code: 'currencies.currency.not_enabled', message: 'x', args: { currency: 'EUR' } }],
            },
          ];
        },
      }),
    );
    renderApp('/admin/exchange-rates');
    const user = userEvent.setup();

    await user.click(await screen.findByRole('button', { name: 'Importar CSV' }, { timeout: 5000 }));
    await user.upload(screen.getByLabelText('Archivo CSV'), new File(['malo'], 'tasas.csv', { type: 'text/csv' }));

    expect(await screen.findByText('Línea 3: La moneda EUR no está habilitada.')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Importar' })).toBeDisabled();
    expect(calls.filter((c) => c.startsWith('POST'))).toHaveLength(1);
  });

  it('sin permiso para cambiarlas solo deja consultarlas', async () => {
    mockApi({ ...me, permissions: ['currencies.rates.read'] }, routes());
    renderApp('/admin/exchange-rates');

    expect(await screen.findAllByRole('button', { name: /Ver el historial/ }, { timeout: 5000 })).toHaveLength(2);
    expect(screen.queryByRole('button', { name: /Corregir|Anular|Registrar|Importar/ })).not.toBeInTheDocument();
  });
});

describe('monedas', () => {
  it('habilita una moneda con los decimales oficiales', async () => {
    const sent: unknown[] = [];
    mockApi(
      me,
      routes({
        'PUT /currencies/JPY': ({ body }) => {
          sent.push(body);
          return [200, { code: 'JPY', decimalPlaces: 0, rounding: 'half_up', isActive: true, rowVersion: 1 }];
        },
      }),
    );
    renderApp('/admin/currencies');
    const user = userEvent.setup();

    expect(await screen.findByRole('rowheader', { name: /USD/ }, { timeout: 5000 })).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Habilitar moneda' }));
    await user.selectOptions(screen.getByLabelText('Moneda'), 'JPY');
    await user.click(screen.getByRole('button', { name: 'Guardar' }));

    await waitFor(() => expect(sent).toEqual([{ decimalPlaces: 0, rounding: 'half_up', isActive: true, rowVersion: null }]));
  });
});

it('el eje usa marcas redondas dentro del rango', () => {
  expect(ticksBetween(930, 945)).toEqual([930, 935, 940, 945]);
});
