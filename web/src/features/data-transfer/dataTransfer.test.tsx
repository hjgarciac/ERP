import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import type { ExportJob, ImportDefinition, ImportJob } from './api';
import type { CurrentIdentity } from '@/shared/auth/me';
import { mockApi, renderApp, type Handler } from '@/test/app';

const me: CurrentIdentity = {
  userId: 'sub-1',
  tenantId: 't-1',
  username: 'ana@example.com',
  email: 'ana@example.com',
  displayName: 'Ana Pérez',
  language: 'es-CO',
  timeZone: 'America/Bogota',
  permissions: ['catalog.products.write'],
  modules: ['catalog'],
  features: [],
  flags: [],
};

const field = (name: string, title: string, required = false) => ({
  name, title, help: '', kind: 'text', required, maxLength: 100, choices: [], scale: null, minimum: null, maximum: null,
});

const products: ImportDefinition = {
  key: 'catalog.products',
  name: 'Productos',
  allowPartial: true,
  keyFields: ['sku'],
  fields: [field('sku', 'SKU', true), field('name', 'Nombre', true), field('base_unit', 'Unidad base', true)],
  options: [],
};

const job = (changes: Partial<ImportJob>): ImportJob => ({
  id: 'j-1',
  definition: 'catalog.products',
  status: 'uploaded',
  fileName: 'erp-viejo.csv',
  format: 'csv',
  headers: ['Código', 'Descripción', 'Unidad'],
  mapping: null,
  options: null,
  decimalSeparator: '.',
  skipInvalid: false,
  totalRows: null,
  processedRows: 0,
  errorRows: 0,
  errorCount: 0,
  errorsTruncated: false,
  appliedRows: 0,
  skippedRows: 0,
  failure: null,
  createdAt: '2026-12-17T14:00:00Z',
  startedAt: null,
  finishedAt: null,
  ...changes,
});

describe('Importar y exportar', () => {
  it('sube un archivo sin plantilla, lo mapea, simula, muestra los errores por fila y carga omitiendo las filas inválidas', async () => {
    let current = job({});
    const sent: Record<string, unknown> = {};
    const routes: Record<string, Handler> = {
      'GET /imports/definitions': () => [200, [products]],
      'GET /imports/definitions/catalog.products/mappings': () => [200, []],
      'POST /imports/definitions/catalog.products/files': ({ body, url, key }) => {
        sent['upload'] = { body, fileName: url.searchParams.get('FileName'), key: Boolean(key) };
        return [201, { job: current, preview: [['V-1', 'Viejo uno', 'unit']], suggestedMapping: {}, isTemplate: false, mappings: [] }];
      },
      'POST /imports/j-1/validation': ({ body }) => {
        sent['validation'] = body;
        current = job({ status: 'validated', totalRows: 3, processedRows: 3, errorRows: 1, errorCount: 1, mapping: (body as { mapping: Record<string, string> }).mapping });
        return [202, job({ status: 'validation_queued' })];
      },
      'GET /imports/j-1': () => [200, current],
      'GET /imports/j-1/errors': () => [
        200,
        {
          items: [{ row: 3, field: 'base_unit', column: 'Unidad', code: 'imports.value.required', message: 'El campo es obligatorio.', value: null, args: null, phase: 'validate' }],
          nextCursor: null,
        },
      ],
      'POST /imports/j-1/confirmation': ({ body }) => {
        sent['confirmation'] = body;
        current = job({ status: 'completed_with_errors', totalRows: 3, processedRows: 3, errorRows: 1, errorCount: 1, appliedRows: 2, skippedRows: 1 });
        return [202, job({ status: 'import_queued', totalRows: 3 })];
      },
    };
    mockApi(me, routes);
    const user = userEvent.setup();
    renderApp('/data-transfer');

    await user.selectOptions(await screen.findByLabelText('¿Qué vas a importar?'), 'catalog.products');
    await user.upload(screen.getByLabelText('Archivo'), new File(['Código,Descripción,Unidad\nV-1,Viejo uno,unit\n'], 'erp-viejo.csv', { type: 'text/csv' }));
    await user.click(screen.getByRole('button', { name: 'Subir archivo' }));

    expect(await screen.findByText(/no usa la plantilla/)).toBeInTheDocument();
    expect(sent['upload']).toEqual({ body: 'Código,Descripción,Unidad\nV-1,Viejo uno,unit\n', fileName: 'erp-viejo.csv', key: true });
    const simulate = screen.getByRole('button', { name: 'Simular importación' });
    expect(simulate).toBeDisabled();
    await user.selectOptions(screen.getByLabelText('SKU *'), 'Código');
    await user.selectOptions(screen.getByLabelText('Nombre *'), 'Descripción');
    await user.selectOptions(screen.getByLabelText('Unidad base *'), 'Unidad');
    await user.type(screen.getByLabelText('Guardar este mapeo como'), 'ERP anterior');
    await user.click(simulate);

    expect(sent['validation']).toEqual({
      mapping: { sku: 'Código', name: 'Descripción', base_unit: 'Unidad' },
      options: {},
      decimalSeparator: '.',
      saveMappingAs: 'ERP anterior',
    });
    const errors = await screen.findByRole('table', { name: 'Errores por fila y columna' }, { timeout: 5000 });
    const row = within(errors).getAllByRole('row')[1]!;
    expect(within(row).getByText('3')).toBeInTheDocument();
    expect(within(row).getByText('Unidad')).toBeInTheDocument();
    expect(within(row).getByText('El campo es obligatorio.')).toBeInTheDocument();

    const load = screen.getByRole('button', { name: 'Cargar 2 filas' });
    expect(load).toBeDisabled();
    await user.click(screen.getByLabelText('Omitir 1 fila con errores'));
    await user.click(load);

    expect(sent['confirmation']).toEqual({ skipInvalid: true });
    expect(await screen.findByText('Se cargaron 2 filas.', {}, { timeout: 5000 })).toBeInTheDocument();
  });

  it('una lista pide la exportación completa al servidor con sus filtros y la descarga aparece en Mis exportaciones', async () => {
    const ready: ExportJob = {
      id: 'x-1', list: 'catalog.products', format: 'xlsx', status: 'completed', processedRows: 50000,
      fileName: 'productos.xlsx', failure: null, createdAt: '2026-12-17T14:00:00Z', finishedAt: '2026-12-17T14:01:00Z',
    };
    const routes: Record<string, Handler> = {
      'GET /imports/definitions': () => [200, []],
      'GET /exports': () => [200, { items: [ready], nextCursor: null }],
      'GET /exports/lists': () => [200, [{ key: 'catalog.products', name: 'Productos', columns: [], parameters: [] }]],
    };
    mockApi(me, routes);
    const user = userEvent.setup();
    renderApp('/data-transfer');

    await user.click(await screen.findByRole('tab', { name: 'Mis exportaciones' }));
    const table = await screen.findByRole('table', { name: 'Mis exportaciones' });
    await waitFor(() => expect(within(table).getByText('Productos')).toBeInTheDocument());
    expect(within(table).getByText('Listo')).toBeInTheDocument();
    expect(within(table).getByRole('button', { name: 'Descargar' })).toBeInTheDocument();
  });
});
