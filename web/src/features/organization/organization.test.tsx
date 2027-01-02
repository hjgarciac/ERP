import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { permissions, type Branch, type Company, type Location, type NumberingSeries, type Warehouse } from './api';
import type { CurrentIdentity } from '@/shared/auth/me';
import type { OrgContext } from '@/shared/layout/org';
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
  modules: ['organization'],
  features: [],
  flags: [],
};
const reader: CurrentIdentity = { ...me, permissions: [permissions.structureRead, permissions.numberingRead] };

const context: OrgContext = {
  companies: [{ id: 'c-1', legalName: 'Empresa Uno', baseCurrency: 'COP', isActive: true }],
  branches: [
    { id: 'b-1', companyId: 'c-1', code: 'NOR', name: 'Norte', timeZone: 'America/Bogota', isActive: true },
    { id: 'b-2', companyId: 'c-1', code: 'SUR', name: 'Sur', timeZone: 'America/Caracas', isActive: true },
  ],
  warehouses: [],
};

const company: Company = {
  id: 'c-1',
  legalName: 'Empresa Uno',
  countryCode: 'CO',
  baseCurrency: 'COP',
  taxIdType: 'TAX',
  taxId: '900123',
  taxIdCheckDigit: '7',
  localizationPackage: null,
  localizationVersion: null,
  ext: {},
  isActive: true,
  rowVersion: 5,
};
const branch: Branch = { ...context.branches[0]!, address: null, municipalityCode: null, rowVersion: 3 };
const warehouse: Warehouse = {
  id: 'w-1',
  branchId: 'b-1',
  code: 'PPAL',
  name: 'Principal',
  type: 'normal',
  allowsNegativeStock: false,
  isActive: true,
  rowVersion: 1,
};
const location = (id: string, name: string, parentId: string | null, hasChildren: boolean): Location => ({
  id,
  warehouseId: 'w-1',
  parentId,
  code: id.toUpperCase(),
  name,
  isActive: true,
  hasChildren,
  rowVersion: 1,
});
const series: NumberingSeries = {
  id: 's-1',
  companyId: 'c-1',
  branchId: 'b-1',
  documentType: 'organization.sample_invoice',
  code: 'FAC',
  prefix: 'F-',
  rangeFrom: 1,
  rangeTo: 1000,
  nextNumber: 996,
  validFrom: '2026-01-01',
  validTo: '2026-12-31',
  isFiscal: true,
  alertPercent: 90,
  alertDays: 30,
  isActive: true,
  version: 4,
  inUse: true,
  remaining: 5,
  alerts: ['running_out'],
};

const page = (...items: unknown[]): [number, unknown] => [200, { items, nextCursor: null }];
const routes = (extra: Record<string, Handler> = {}): Record<string, Handler> => ({
  ...extra,
  'GET /organization/context': () => [200, context],
  'GET /organization/options': () => [
    200,
    { countries: ['CO', 'US', 'VE'], currencies: ['COP', 'USD'], documentTypes: ['organization.sample_invoice'], localizationPackages: [] },
  ],
  'GET /organization/companies': () => page(company),
  'GET /organization/branches': () => page(branch),
  'GET /organization/warehouses': () => page(warehouse),
  'GET /organization/numbering-series/alerts': () => [200, { items: [series] }],
  'GET /organization/numbering-series': () => page(series),
  // Van primero, que es como se buscan, y sustituyen a las de siempre.
  ...extra,
});

beforeEach(() => localStorage.clear());

describe('empresas y sucursales', () => {
  it('edita una empresa con una versión anterior del paquete sin perder sus datos y explica por qué no se puede', async () => {
    const sent: unknown[] = [];
    const older: Company = { ...company, localizationPackage: 'xx', localizationVersion: '0.9.0', ext: { regime: 'x' } };
    mockApi(
      me,
      routes({
        'PUT /organization/companies/c-1': ({ body }) => {
          sent.push(body);
          return sent.length === 1 ? problem(409, 'organization.company.in_use') : [200, older];
        },
        'GET /organization/companies': () => page(older),
      }),
    );
    renderApp('/admin/companies');
    const user = userEvent.setup();

    await user.click(await screen.findByRole('button', { name: 'Editar Empresa Uno' }, { timeout: 5000 }));
    const dialog = within(screen.getByRole('dialog'));
    await user.selectOptions(await dialog.findByLabelText('Moneda base'), 'USD');
    await user.click(dialog.getByRole('button', { name: 'Guardar' }));
    expect(await dialog.findByRole('alert')).toHaveTextContent('La empresa ya emitió documentos');

    await user.selectOptions(dialog.getByLabelText('Moneda base'), 'COP');
    await user.clear(dialog.getByLabelText('Dígito de verificación'));
    await user.click(dialog.getByRole('button', { name: 'Guardar' }));
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    const { id: _, ...fields } = older;
    expect(sent[1]).toEqual({ ...fields, taxIdCheckDigit: null });
  });

  it('pide los datos fiscales del paquete de país y guarda los que cambian con sus fechas', async () => {
    let sent: { ext?: unknown; taxIdType?: string } = {};
    const yesNo = [
      { code: 'yes', name: 'Sí' },
      { code: 'no', name: 'No' },
    ];
    mockApi(me, {
      'PUT /organization/companies/c-1': ({ body }) => {
        sent = body as typeof sent;
        return [200, company];
      },
      'GET /organization/options': () => [
        200,
        {
          countries: ['CO'],
          currencies: ['COP'],
          documentTypes: [],
          localizationPackages: [
            {
              code: 'xx',
              version: '1.0.0',
              country: 'CO',
              taxIdTypes: [
                { code: 'xx_tax', name: 'Número tributario', help: 'La letra y ocho números: J-12345678.' },
                { code: 'xx_other', name: 'Otro', help: null },
              ],
              companyAttributes: [
                { code: 'xx.agent', name: 'Agente', required: true, multiple: false, options: yesNo },
                { code: 'xx.activity', name: 'Actividad', required: false, multiple: false, options: [] },
                { code: 'xx.note', name: 'Nota', required: false, multiple: false, options: [] },
                {
                  code: 'xx.duty',
                  name: 'Responsabilidad',
                  required: false,
                  multiple: true,
                  options: [
                    { code: 'a', name: 'Una' },
                    { code: 'b', name: 'Otra' },
                  ],
                },
              ],
            },
          ],
        },
      ],
      'GET /organization/context': () => [200, context],
      'GET /organization/companies': () => page({ ...company, ext: { 'xx.activity': '4711', old: 'x' } }),
      'GET /organization/branches': () => page(branch),
    });
    renderApp('/admin/companies');
    const user = userEvent.setup();

    await user.click(await screen.findByRole('button', { name: 'Editar Empresa Uno' }, { timeout: 5000 }));
    const dialog = within(screen.getByRole('dialog'));
    await user.selectOptions(await dialog.findByLabelText('Paquete de localización'), 'xx 1.0.0');
    await user.selectOptions(dialog.getByLabelText('Tipo de identificación fiscal'), 'Otro');
    expect(dialog.getByLabelText('Identificación fiscal')).not.toHaveAccessibleDescription();
    await user.selectOptions(dialog.getByLabelText('Tipo de identificación fiscal'), 'Número tributario');
    expect(dialog.getByLabelText('Identificación fiscal')).toHaveAccessibleDescription('La letra y ocho números: J-12345678.');
    expect(dialog.getByLabelText('Actividad')).toHaveValue('4711');
    expect(dialog.getByRole('button', { name: 'Guardar' })).toBeDisabled();

    await user.selectOptions(dialog.getByLabelText('Agente'), 'Sí');
    await user.click(dialog.getByRole('button', { name: 'Agregar un cambio con fecha a Agente' }));
    await user.type(dialog.getByLabelText('Agente (1): hasta'), '2026-06-30');
    await user.selectOptions(dialog.getByLabelText('Agente (2)'), 'No');
    await user.type(dialog.getByLabelText('Agente (2): desde'), '2026-07-01');
    await user.selectOptions(dialog.getByLabelText('Responsabilidad'), 'Una');
    await user.click(dialog.getByRole('button', { name: 'Agregar otro valor a Responsabilidad' }));
    await user.selectOptions(dialog.getByLabelText('Responsabilidad (2)'), 'Otra');
    await user.click(dialog.getByRole('button', { name: 'Guardar' }));

    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    expect(sent.taxIdType).toBe('xx_tax');
    expect(sent.ext).toEqual({
      'xx.agent': [
        { value: 'yes', from: null, to: '2026-06-30' },
        { value: 'no', from: '2026-07-01', to: null },
      ],
      'xx.activity': '4711',
      'xx.duty': [
        { value: 'a', from: null, to: null },
        { value: 'b', from: null, to: null },
      ],
    });
  });

  it('crea una sucursal en la empresa de la cabecera', async () => {
    let sent: unknown;
    mockApi(
      me,
      routes({
        'POST /organization/branches': ({ body }) => {
          sent = body;
          return [201, branch];
        },
      }),
    );
    renderApp('/admin/companies');
    const user = userEvent.setup();

    await user.click(await screen.findByRole('button', { name: 'Nueva sucursal' }, { timeout: 5000 }));
    const dialog = within(screen.getByRole('dialog'));
    expect(dialog.getByLabelText('Empresa')).toHaveValue('c-1');
    await user.type(dialog.getByLabelText('Código'), 'OCC');
    await user.type(dialog.getByLabelText('Nombre'), 'Occidente');
    await user.type(dialog.getByLabelText('Código del municipio'), '11001');
    await user.selectOptions(dialog.getByLabelText('Zona horaria'), 'America/Caracas');
    await user.click(dialog.getByRole('button', { name: 'Guardar' }));
    await waitFor(() =>
      expect(sent).toEqual({
        companyId: 'c-1',
        code: 'OCC',
        name: 'Occidente',
        address: null,
        municipalityCode: '11001',
        timeZone: 'America/Caracas',
        isActive: true,
      }),
    );
  });

  it('con permiso solo de consulta no ofrece crear ni editar', async () => {
    mockApi(reader, routes());
    renderApp('/admin/companies');
    expect(await screen.findByRole('cell', { name: 'TAX 900123-7' }, { timeout: 5000 })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Nueva|Editar/ })).not.toBeInTheDocument();
  });
});

describe('almacenes', () => {
  it('lista los de la sucursal elegida y crea una ubicación dentro de otra', async () => {
    let sent: unknown;
    const asked: string[] = [];
    mockApi(
      me,
      routes({
        'GET /organization/warehouses/w-1/locations': ({ url }) => {
          const parent = url.searchParams.get('parentId');
          asked.push(parent ?? 'raíz');
          return parent ? page(location('e1', 'Estante 1', 'p1', false)) : page(location('p1', 'Pasillo 1', null, true));
        },
        'POST /organization/warehouses/w-1/locations': ({ body }) => {
          sent = body;
          return [201, location('e2', 'Estante 2', 'p1', false)];
        },
      }),
    );
    renderApp('/admin/warehouses');
    const user = userEvent.setup();

    await user.click(await screen.findByRole('button', { name: 'Ver las ubicaciones de Principal' }, { timeout: 5000 }));
    expect(await screen.findByText('Pasillo 1')).toBeInTheDocument();
    expect(asked).toEqual(['raíz']);
    await user.click(screen.getByRole('button', { name: 'Contenido de Pasillo 1' }));
    expect(await screen.findByText('Estante 1')).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Nueva ubicación en Pasillo 1' }));
    const dialog = within(screen.getByRole('dialog'));
    await user.type(dialog.getByLabelText('Código'), 'E2');
    await user.type(dialog.getByLabelText('Nombre'), 'Estante 2');
    await user.click(dialog.getByRole('button', { name: 'Guardar' }));
    await waitFor(() => expect(sent).toEqual({ parentId: 'p1', code: 'E2', name: 'Estante 2', isActive: true }));
  });
});

describe('numeración', () => {
  it('avisa de las series por agotarse y, si ya numeraron, solo deja cambiar hasta cuándo sirven', async () => {
    let sent: unknown;
    mockApi(
      me,
      routes({
        'PUT /organization/numbering-series/s-1': ({ body }) => {
          sent = body;
          return [200, series];
        },
      }),
    );
    renderApp('/admin/numbering');
    const user = userEvent.setup();

    const alerts = await screen.findByRole('region', { name: 'Series que necesitan atención' }, { timeout: 5000 });
    expect(alerts).toHaveTextContent('FAC · Norte: Quedan 5 números.');
    expect(await screen.findByRole('cell', { name: 'F-996' })).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Editar FAC' }));
    const dialog = within(screen.getByRole('dialog'));
    for (const label of [
      'Tipo de documento', 'Código', 'Prefijo', 'Desde', 'Siguiente número', 'Periodo en el número', 'Cifras del consecutivo', 'Vigente desde',
      'Numeración fiscal',
    ]) {
      expect(await dialog.findByLabelText(label)).toBeDisabled();
    }
    await user.clear(dialog.getByLabelText('Hasta'));
    await user.type(dialog.getByLabelText('Hasta'), '2000');
    await user.click(dialog.getByRole('button', { name: 'Guardar' }));
    await waitFor(() => expect(sent).toMatchObject({ rangeTo: 2000, nextNumber: null, version: 4 }));
  });

  it('guarda el periodo y los ceros de una serie, y muestra cómo sale el siguiente número', async () => {
    let sent: unknown;
    const formatted = { ...series, prefix: 'R-', nextNumber: 7, numberPeriod: 'year_month', numberDigits: 8, alerts: [] };
    mockApi(
      me,
      routes({
        'GET /organization/numbering-series': () => page(formatted),
        'POST /organization/numbering-series': ({ body }) => {
          sent = body;
          return [201, formatted];
        },
      }),
    );
    renderApp('/admin/numbering');
    const user = userEvent.setup();
    expect(await screen.findByRole('cell', { name: /^R-\d{6}00000007$/ }, { timeout: 5000 })).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Nueva serie' }));
    const dialog = within(screen.getByRole('dialog'));
    await user.selectOptions(await dialog.findByLabelText('Tipo de documento'), 'organization.sample_invoice');
    await user.type(dialog.getByLabelText('Código'), 'RET');
    await user.selectOptions(dialog.getByLabelText('Periodo en el número'), 'Año y mes (202612)');
    await user.type(dialog.getByLabelText('Cifras del consecutivo'), '8');
    await user.click(dialog.getByRole('button', { name: 'Guardar' }));
    await waitFor(() => expect(sent).toMatchObject({ code: 'RET', numberPeriod: 'year_month', numberDigits: 8 }));
  });

  it('una serie nueva empieza hoy con la fecha de su sucursal', async () => {
    // Las 04:30 UTC: en Bogotá aún es el día anterior; en Caracas, ya es el siguiente.
    vi.useFakeTimers({ toFake: ['Date'], now: new Date('2026-03-02T04:30:00Z') });
    try {
      mockApi(me, routes());
      renderApp('/admin/numbering');
      const user = userEvent.setup();
      await user.click(await screen.findByRole('button', { name: 'Nueva serie' }, { timeout: 5000 }));
      const dialog = within(screen.getByRole('dialog'));
      expect(await dialog.findByLabelText('Vigente desde')).toHaveValue('2026-03-01');
      await user.selectOptions(dialog.getByLabelText('Sucursal'), 'Sur');
      expect(dialog.getByLabelText('Vigente desde')).toHaveValue('2026-03-02');
    } finally {
      vi.useRealTimers();
    }
  });
});
