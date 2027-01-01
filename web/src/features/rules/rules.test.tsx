import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import type { Rule, RuleDefinition, RuleSetVersion, ValueUnit, VersionSummary } from './api';
import type { CurrentIdentity } from '@/shared/auth/me';
import enRules from '@/shared/i18n/locales/en-US/rules.json';
import enErrors from '@/shared/i18n/locales/en-US/errors.json';
import esRules from '@/shared/i18n/locales/es-CO/rules.json';
import esErrors from '@/shared/i18n/locales/es-CO/errors.json';
import { toastStore } from '@/shared/ui/toast-store';
import { mockApi, problem, renderApp, type Handler } from '@/test/app';

const me: CurrentIdentity = {
  userId: 'sub-1',
  tenantId: 't-1',
  username: 'ana@example.com',
  email: 'ana@example.com',
  displayName: 'Ana Pérez',
  language: 'es-CO',
  timeZone: 'America/Bogota',
  permissions: ['rules.sets.read', 'rules.sets.manage', 'rules.sets.publish'],
  modules: ['rules'],
  features: [],
  flags: [],
};

const definition: RuleDefinition = {
  key: 'rules.sample',
  attributes: [
    { key: 'document.total', kind: 'number', required: false, options: [], unitField: null },
    { key: 'party.kind', kind: 'text', required: false, options: ['company', 'person'], unitField: null },
  ],
  outcome: [
    { key: 'percent', kind: 'number', required: true, options: [], unitField: null },
    { key: 'needs_approval', kind: 'boolean', required: false, options: [], unitField: null },
  ],
};

const rule: Rule = {
  id: 'r-1',
  code: 'grandes',
  description: null,
  priority: 10,
  combination: 'exclusive',
  validFrom: '2026-01-01',
  validTo: null,
  condition: {
    op: 'and',
    conditions: [
      { op: 'gt', attribute: 'document.total', value: { units: '27', of: 'REF' } },
      { op: 'eq', attribute: 'party.kind', value: 'company' },
    ],
  },
  outcome: { percent: '12.5' },
};

const version = (extra: Partial<RuleSetVersion> = {}): RuleSetVersion => ({
  id: 'v-2',
  code: 'descuentos',
  version: 2,
  name: 'Descuentos',
  definitionKey: 'rules.sample',
  status: 'draft',
  publishedAt: null,
  publishedBy: null,
  publishReason: null,
  rules: [rule],
  rowVersion: 7,
  ...extra,
});

const history: VersionSummary[] = [
  { id: 'v-2', version: 2, name: 'Descuentos', status: 'draft', publishedAt: null, publishedBy: null, publishReason: null },
  { id: 'v-1', version: 1, name: 'Descuentos', status: 'published', publishedAt: '2026-11-01T12:00:00Z', publishedBy: 'Luis Gómez', publishReason: 'Alta' },
];

const unit: ValueUnit = { id: 'u-1', code: 'REF', validFrom: '2026-01-01', validTo: null, value: '100.5', rateCurrency: null, rateType: null, rowVersion: 3 };

const routes = (extra: Record<string, Handler> = {}): Record<string, Handler> => ({
  'GET /rules/definitions': () => [200, { items: [definition] }],
  'GET /rules/versions/v-2': () => [200, version()],
  'GET /rules/sets/descuentos/versions': () => [200, { items: history, nextCursor: null }],
  'GET /rules/value-units': () => [200, { items: [unit], nextCursor: null }],
  ...extra,
});

const toasts = () => toastStore.get().map((x) => x.title);

describe('editor de reglas', () => {
  it('explica cada regla en una frase', async () => {
    mockApi(me, routes());
    renderApp('/admin/rules/v-2');
    const card = await screen.findByRole('region', { name: 'grandes' });
    expect(card).toHaveTextContent('Cuando Total del documento es mayor que 27 × REF y Tipo de tercero es igual a Empresa');
    expect(card).toHaveTextContent('Resultado: Porcentaje: 12,5');
    expect(await screen.findByText(/Publicada por Luis Gómez/)).toBeInTheDocument();
  });

  it('crea una regla eligiendo de listas, sin escribir sintaxis', async () => {
    const bodies: unknown[] = [];
    mockApi(
      me,
      routes({
        'POST /rules/versions/v-2/rules': ({ body, key }) => {
          bodies.push(body);
          expect(key).not.toBeNull();
          return [200, version({ rowVersion: 8, rules: [rule, { ...rule, id: 'r-2', code: 'personas' }] })];
        },
      }),
    );
    renderApp('/admin/rules/v-2');
    await userEvent.click(await screen.findByRole('button', { name: 'Nueva regla' }));
    const form = screen.getByRole('region', { name: 'Nueva regla' });
    expect(form).toHaveTextContent('Sin condiciones, la regla se cumple siempre.');

    await userEvent.type(within(form).getByLabelText('Código'), 'personas');
    await userEvent.click(within(form).getByRole('button', { name: 'Añadir condición' }));
    const first = within(form).getByRole('group', { name: 'Condición 1' });
    await userEvent.selectOptions(within(first).getByRole('combobox', { name: 'Comparación' }), 'es mayor o igual que');
    await userEvent.type(within(first).getByRole('spinbutton', { name: 'Valor' }), '2.5');
    await userEvent.selectOptions(await within(first).findByRole('combobox', { name: 'Unidad de: Valor' }), '× REF');

    await userEvent.click(within(form).getByRole('button', { name: 'Añadir condición' }));
    const second = within(form).getByRole('group', { name: 'Condición 2' });
    await userEvent.selectOptions(within(second).getByRole('combobox', { name: 'Dato' }), 'Tipo de tercero');
    await userEvent.selectOptions(within(second).getByRole('combobox', { name: 'Comparación' }), 'es uno de');
    await userEvent.click(within(second).getByRole('checkbox', { name: 'Persona' }));
    await userEvent.selectOptions(within(form).getByRole('combobox', { name: 'Cuándo se cumple el grupo' }), 'No se cumple ninguna');
    expect(form).toHaveTextContent(
      'Cuando no se cumple que (Total del documento es mayor o igual que 2,5 × REF o Tipo de tercero es uno de Empresa, Persona)',
    );

    await userEvent.type(within(form).getByLabelText('Porcentaje'), '0.1');
    await userEvent.selectOptions(within(form).getByLabelText('Exige aprobación (opcional)'), 'No');
    await userEvent.click(within(form).getByRole('button', { name: 'Guardar regla' }));

    await waitFor(() => expect(toasts()).toContain('Regla personas guardada.'));
    expect(bodies).toEqual([
      {
        code: 'personas',
        description: null,
        priority: 20,
        combination: 'cumulative',
        validFrom: expect.stringMatching(/^\d{4}-\d{2}-\d{2}$/) as string,
        validTo: null,
        condition: {
          op: 'not',
          condition: {
            op: 'or',
            conditions: [
              { op: 'gte', attribute: 'document.total', value: { units: '2.5', of: 'REF' } },
              { op: 'in', attribute: 'party.kind', values: ['company', 'person'] },
            ],
          },
        },
        outcome: { percent: '0.1', needs_approval: false },
        rowVersion: 7,
      },
    ]);
    expect(screen.queryByRole('region', { name: 'Nueva regla' })).not.toBeInTheDocument();
  });

  it('señala el campo o la condición que rechazó la Api', async () => {
    let failure: [number, unknown] = problem(400, 'rules.value.invalid', { args: { path: '$.conditions[1]', field: 'party.kind' } });
    mockApi(me, routes({ 'PUT /rules/versions/v-2/rules/r-1': () => failure }));
    renderApp('/admin/rules/v-2');
    await userEvent.click(await screen.findByRole('button', { name: 'Editar la regla grandes' }));
    const save = screen.getByRole('button', { name: 'Guardar regla' });

    await userEvent.click(save);
    await waitFor(() =>
      expect(screen.getByRole('group', { name: 'Condición 2' })).toHaveTextContent('El valor no es del tipo que se espera.'),
    );
    expect(screen.getByRole('group', { name: 'Condición 1' })).not.toHaveTextContent('El valor no es del tipo que se espera.');

    failure = problem(400, 'rules.outcome.required', { args: { field: 'percent' } });
    await userEvent.click(save);
    await waitFor(() => expect(screen.getByLabelText('Porcentaje')).toHaveAccessibleDescription('Falta el campo Porcentaje del resultado.'));
  });

  it('si otra persona cambió el borrador no lo pisa, ni siquiera tras un refresco en segundo plano', async () => {
    let rowVersion = 7;
    const sent: unknown[] = [];
    mockApi(
      me,
      routes({
        'GET /rules/versions/v-2': () => [200, version({ rowVersion, name: rowVersion === 7 ? 'Descuentos' : 'Cambiado por Luis' })],
        'PUT /rules/versions/v-2/rules/r-1': ({ body }) => {
          sent.push((body as { rowVersion: number }).rowVersion);
          return problem(409, 'concurrency.conflict');
        },
      }),
    );
    renderApp('/admin/rules/v-2');
    await userEvent.click(await screen.findByRole('button', { name: 'Editar la regla grandes' }));
    rowVersion = 8;
    await userEvent.click(screen.getByRole('button', { name: 'Guardar regla' }));
    await userEvent.click(await screen.findByRole('button', { name: 'Reintentar' }));

    expect(await screen.findByRole('heading', { name: 'Cambiado por Luis' })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Guardar regla' })).not.toBeInTheDocument();
    expect(sent).toEqual([7]);
  });

  it('publicar exige el motivo y deja la versión sin edición', async () => {
    const bodies: unknown[] = [];
    mockApi(
      me,
      routes({
        'POST /rules/versions/v-2/publication': ({ body }) => {
          bodies.push(body);
          return (body as { reason: string }).reason
            ? [200, version({ status: 'published', publishedAt: '2026-12-01T12:00:00Z', publishedBy: 'Ana Pérez', publishReason: 'Nuevo año', rowVersion: 9 })]
            : problem(400, 'validation.failed', { errors: { reason: [{ code: 'validation.required' }] } });
        },
      }),
    );
    renderApp('/admin/rules/v-2');
    await userEvent.click(await screen.findByRole('button', { name: 'Publicar' }));
    const dialog = screen.getByRole('dialog');
    await userEvent.click(within(dialog).getByRole('button', { name: 'Publicar' }));
    await waitFor(() => expect(within(dialog).getByLabelText('Motivo')).toBeInvalid());
    await userEvent.type(within(dialog).getByLabelText('Motivo'), 'Nuevo año');
    await userEvent.click(within(dialog).getByRole('button', { name: 'Publicar' }));

    await waitFor(() => expect(toasts()).toContain('Versión 2 publicada.'));
    expect(bodies.at(-1)).toEqual({ reason: 'Nuevo año', rowVersion: 7 });
    expect(await screen.findByText(/Publicada por Ana Pérez/)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Nueva regla' })).not.toBeInTheDocument();
  });

  it('quien solo consulta puede simular, pero no ve nada que cambie las reglas', async () => {
    mockApi({ ...me, permissions: ['rules.sets.read'] }, routes());
    renderApp('/admin/rules/v-2');
    await screen.findByRole('region', { name: 'grandes' });
    expect(screen.getByRole('button', { name: 'Simular' })).toBeEnabled();
    for (const name of ['Nueva regla', 'Editar la regla grandes', 'Quitar la regla grandes', 'Publicar', 'Descartar borrador', 'Cambiar nombre']) {
      expect(screen.queryByRole('button', { name })).not.toBeInTheDocument();
    }
  });

  it('si el tipo de reglas ya no existe, se consulta sin editar ni simular', async () => {
    mockApi(me, routes({ 'GET /rules/definitions': () => [200, { items: [] }] }));
    renderApp('/admin/rules/v-2');
    expect(await screen.findByRole('alert')).toHaveTextContent('no editar ni simular');
    expect(screen.queryByRole('button', { name: 'Simular' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Nueva regla' })).not.toBeInTheDocument();
  });
});

describe('simulador', () => {
  it('compara con la versión vigente y explica por qué se aplicó cada regla', async () => {
    const bodies: unknown[] = [];
    mockApi(
      me,
      routes({
        'POST /rules/versions/v-2/simulation': ({ body }) => {
          bodies.push(body);
          return [
            200,
            {
              publishedVersion: 1,
              cases: [
                {
                  name: 'Caso 1',
                  date: '2026-06-15',
                  changed: true,
                  reordered: false,
                  draft: {
                    error: null,
                    rules: [
                      {
                        code: 'grandes',
                        status: 'applied',
                        outcome: { percent: '12.5' },
                        condition: {
                          path: '$',
                          operator: 'and',
                          attribute: null,
                          passed: true,
                          children: [{ path: '$.conditions[0]', operator: 'gt', attribute: 'document.total', passed: true, children: [] }],
                        },
                      },
                    ],
                  },
                  published: { error: null, rules: [] },
                  differences: [{ kind: 'outcome_changed', ruleCode: 'grandes', before: { percent: '10' }, after: { percent: '12.5' } }],
                },
                {
                  name: 'Caso 2',
                  date: '2030-01-01',
                  changed: false,
                  reordered: false,
                  draft: { error: { code: 'rules.value_unit.not_available', messageKey: '', args: { unit: 'REF' } }, rules: [] },
                  published: null,
                  differences: [],
                },
              ],
            },
          ];
        },
      }),
    );
    renderApp('/admin/rules/v-2');
    const first = within(await screen.findByRole('group', { name: 'Caso 1' }));
    await userEvent.type(first.getByLabelText('Total del documento'), '5000.25');
    await userEvent.click(first.getByRole('button', { name: 'Duplicar caso' }));
    const second = within(screen.getByRole('group', { name: 'Caso 2' }));
    await userEvent.selectOptions(second.getByLabelText('Tipo de tercero'), 'Persona');
    await userEvent.click(screen.getByRole('button', { name: 'Simular' }));

    const result = await screen.findByRole('article', { name: 'Caso 1' });
    expect(bodies).toMatchObject([
      {
        cases: [
          { name: 'Caso 1', context: { 'document.total': '5000.25' } },
          { name: 'Caso 2', context: { 'document.total': '5000.25', 'party.kind': 'person' } },
        ],
      },
    ]);
    expect(result).toHaveTextContent('grandes pasaría de (Porcentaje: 10) a (Porcentaje: 12,5).');
    await userEvent.click(within(result).getByText('Ver por qué (grandes)'));
    expect(within(result).getByText('Total del documento es mayor que 27 × REF')).toBeVisible();
    expect(screen.getByRole('article', { name: 'Caso 2' })).toHaveTextContent('La unidad REF no tiene un valor para esa fecha.');
  });

  it('pide el valor de una unidad ligada a una tasa cuando hace falta', async () => {
    const bodies: { cases: unknown[] }[] = [];
    mockApi(
      me,
      routes({
        'POST /rules/versions/v-2/simulation': ({ body }) => {
          bodies.push(body as { cases: unknown[] });
          const error = { code: 'rules.value_unit.rate_missing', messageKey: '', args: { unit: 'IDX' } };
          return [
            200,
            {
              publishedVersion: null,
              cases: [
                {
                  name: 'Caso 1', date: '2026-06-15', changed: false, reordered: false, differences: [], published: null,
                  draft: { error: bodies.length === 1 ? error : null, rules: [] },
                },
              ],
            },
          ];
        },
      }),
    );
    renderApp('/admin/rules/v-2');
    await userEvent.click(await screen.findByRole('button', { name: 'Simular' }));
    expect(await screen.findByText('La unidad IDX está ligada a una tasa de cambio y falta su valor.')).toBeVisible();
    await userEvent.type(screen.getByLabelText('Valor supuesto de IDX'), '40.5');
    await userEvent.click(screen.getByRole('button', { name: 'Simular' }));
    await waitFor(() => expect(bodies).toHaveLength(2));
    expect(bodies[0]?.cases[0]).not.toHaveProperty('unitValues');
    expect(bodies[1]?.cases[0]).toMatchObject({ unitValues: { IDX: '40.5' } });
  });
});

describe('conjuntos y unidades', () => {
  it('crea un conjunto y abre su borrador', async () => {
    mockApi(
      me,
      routes({
        'GET /rules/sets': () => [200, { items: [], nextCursor: null }],
        'POST /rules/sets': ({ body }) =>
          (body as { code: string }).code === 'descuentos' ? [201, version({ version: 1, rules: [] })] : problem(400, 'rules.rule_set.code_invalid'),
      }),
    );
    const router = renderApp('/admin/rules');
    await userEvent.click(await screen.findByRole('button', { name: 'Nuevo conjunto' }));
    const dialog = within(screen.getByRole('dialog'));
    await userEvent.type(await dialog.findByLabelText('Nombre'), 'Descuentos');
    await userEvent.type(dialog.getByLabelText('Código'), 'Descuentos');
    await userEvent.click(dialog.getByRole('button', { name: 'Crear conjunto' }));
    await waitFor(() => expect(dialog.getByLabelText('Código')).toBeInvalid());
    await userEvent.clear(dialog.getByLabelText('Código'));
    await userEvent.type(dialog.getByLabelText('Código'), 'descuentos');
    await userEvent.click(dialog.getByRole('button', { name: 'Crear conjunto' }));
    await waitFor(() => expect(router.state.location.pathname).toBe('/admin/rules/v-2'));
    expect(await screen.findByText('Aún no hay reglas.')).toBeInTheDocument();
  });

  it('corrige el valor de una unidad sin perder decimales', async () => {
    const bodies: unknown[] = [];
    mockApi(
      me,
      routes({
        'GET /rules/value-units': () => [200, { items: [{ ...unit, value: '12345678901.12345670' }], nextCursor: null }],
        'PUT /rules/value-units/u-1': ({ body }) => {
          bodies.push(body);
          return [200, { ...unit, rowVersion: 4 }];
        },
      }),
    );
    renderApp('/admin/rules/units');
    expect(await screen.findByText('12.345.678.901,1234567')).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: /^Corregir REF/ }));
    const dialog = within(screen.getByRole('dialog'));
    expect(dialog.getByLabelText('Código')).toBeDisabled();
    await userEvent.type(dialog.getByLabelText('Hasta'), '2026-12-31');
    await userEvent.click(dialog.getByRole('button', { name: 'Guardar' }));
    await waitFor(() => expect(toasts()).toContain('Valor guardado.'));
    expect(bodies).toEqual([{ validFrom: '2026-01-01', validTo: '2026-12-31', value: '12345678901.1234567', rateCurrency: null, rateType: null, rowVersion: 3 }]);
  });

  it('liga una unidad a una tasa de cambio', async () => {
    const bodies: unknown[] = [];
    mockApi(
      { ...me, permissions: [...me.permissions, 'currencies.rates.read'] },
      routes({
        'GET /currencies/rate-types': () => [
          200,
          { items: [{ code: 'official', name: null, providerCode: null }], providers: [], currencies: ['EUR', 'USD'] },
        ],
        'GET /rules/value-units': () => [200, { items: [{ ...unit, value: '1', rateCurrency: 'EUR', rateType: 'official' }], nextCursor: null }],
        'POST /rules/value-units': ({ body }) => {
          bodies.push(body);
          return [201, unit];
        },
      }),
    );
    renderApp('/admin/rules/units');
    expect(await screen.findByText(/^1 EUR \(tasa .+\)$/)).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Nuevo valor' }));
    const dialog = within(screen.getByRole('dialog'));
    await userEvent.type(dialog.getByLabelText('Código'), 'IDX');
    await userEvent.type(dialog.getByLabelText('Desde'), '2026-01-01');
    await userEvent.type(dialog.getByLabelText('Valor'), '2');
    await userEvent.selectOptions(await dialog.findByRole('combobox', { name: 'Moneda' }), 'USD');
    await userEvent.selectOptions(dialog.getByRole('combobox', { name: 'Tipo de tasa' }), 'official');
    await userEvent.click(dialog.getByRole('button', { name: 'Guardar' }));
    await waitFor(() =>
      expect(bodies).toEqual([{ code: 'IDX', validFrom: '2026-01-01', validTo: null, value: '2', rateCurrency: 'USD', rateType: 'official' }]),
    );
  });

  it('sin el permiso, ninguna pantalla abre', async () => {
    mockApi({ ...me, permissions: [] }, {});
    renderApp('/admin/rules');
    expect(await screen.findByRole('alert')).toHaveTextContent('No tienes acceso a esta pantalla');
  });
});

it('los dos idiomas tienen las mismas claves', () => {
  const keys = (value: object, prefix = ''): string[] =>
    Object.entries(value).flatMap(([key, child]) =>
      typeof child === 'object' && child !== null ? keys(child as object, `${prefix}${key}.`) : [prefix + key],
    );
  expect(keys(enRules).sort()).toEqual(keys(esRules).sort());
  expect(keys(enErrors.rules).sort()).toEqual(keys(esErrors.rules).sort());
});
