import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { vi } from 'vitest';
import * as csv from './csv';
import { DataTable } from './DataTable';
import type { CursorPage, DataTableColumn, DataTableQuery } from './types';
import { toastStore } from '../toast-store';
import { renderWithProviders } from '@/test/render';

interface Row {
  id: string;
  name: string;
  amount: string;
}

const rows: Row[] = Array.from({ length: 25 }, (_, i) => ({
  id: String(i + 1),
  name: `Item ${String(i + 1).padStart(2, '0')}`,
  amount: `${i + 1}.50`,
}));

/** Fuente keyset de prueba: cursor = id de la última fila. */
function createSource() {
  return vi.fn((query: DataTableQuery): Promise<CursorPage<Row>> => {
    let data = rows.filter((r) => !query.filters['q'] || r.name.includes(query.filters['q']));
    if (query.sort?.direction === 'desc') data = [...data].reverse();
    const start = query.cursor ? data.findIndex((r) => r.id === query.cursor) + 1 : 0;
    const items = data.slice(start, start + query.limit);
    const last = items[items.length - 1];
    return Promise.resolve({ items, nextCursor: last && start + query.limit < data.length ? last.id : null });
  });
}

const columns: DataTableColumn<Row>[] = [
  { id: 'name', header: 'Nombre', cell: (r) => r.name, sortable: true, csv: (r) => r.name },
  { id: 'amount', header: 'Monto', cell: (r) => r.amount, align: 'end', csv: (r) => ({ decimal: r.amount }) },
];

function renderTable(fetchPage = createSource()) {
  renderWithProviders(
    <DataTable
      caption="Prueba"
      columns={columns}
      queryKey={['test', Math.random()]}
      fetchPage={fetchPage}
      getRowId={(r) => r.id}
      initialPageSize={10}
      exportFileName="prueba"
    />,
  );
  return fetchPage;
}

const bodyRows = () => within(screen.getAllByRole('rowgroup')[1]!).getAllByRole('row');

describe('DataTable', () => {
  it('muestra la primera página y navega con el cursor de la Api, no con OFFSET', async () => {
    const user = userEvent.setup();
    const fetchPage = renderTable();
    expect(await screen.findByText('Item 01')).toBeInTheDocument();
    expect(bodyRows()).toHaveLength(10);
    expect(screen.getByText('Página 1 · 10 filas')).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: /siguiente/i }));
    expect(await screen.findByText('Item 11')).toBeInTheDocument();
    expect(fetchPage).toHaveBeenLastCalledWith(expect.objectContaining({ cursor: '10', limit: 10 }), expect.anything());

    await user.click(screen.getByRole('button', { name: /siguiente/i }));
    expect(await screen.findByText('Item 21')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /siguiente/i })).toBeDisabled();

    await user.click(screen.getByRole('button', { name: /anterior/i }));
    expect(await screen.findByText('Item 11')).toBeInTheDocument();
  });

  it('ordena al pulsar la cabecera (asc → desc → sin orden), lo anuncia con aria-sort y vuelve a la página 1', async () => {
    const user = userEvent.setup();
    const fetchPage = renderTable();
    await screen.findByText('Item 01');
    const header = screen.getByRole('columnheader', { name: /nombre/i });
    expect(header).toHaveAttribute('aria-sort', 'none');

    await user.click(within(header).getByRole('button'));
    await waitFor(() => expect(header).toHaveAttribute('aria-sort', 'ascending'));
    await user.click(within(header).getByRole('button'));
    await waitFor(() => expect(header).toHaveAttribute('aria-sort', 'descending'));
    expect(await screen.findByText('Item 25')).toBeInTheDocument();
    expect(fetchPage).toHaveBeenLastCalledWith(
      expect.objectContaining({ cursor: null, sort: { columnId: 'name', direction: 'desc' } }),
      expect.anything(),
    );
  });

  it('filtra con la búsqueda general (con espera) y reinicia el cursor', async () => {
    const user = userEvent.setup();
    const fetchPage = renderTable();
    await screen.findByText('Item 01');
    await user.type(screen.getByRole('searchbox', { name: /buscar/i }), 'Item 2');
    await waitFor(() =>
      expect(fetchPage).toHaveBeenLastCalledWith(expect.objectContaining({ cursor: null, filters: { q: 'Item 2' } }), expect.anything()),
    );
    expect(await screen.findByText('Item 25')).toBeInTheDocument();
    await waitFor(() => expect(bodyRows()).toHaveLength(6));
  });

  it('exporta a CSV todas las páginas con el mismo orden y filtros', async () => {
    const user = userEvent.setup();
    const download = vi.spyOn(csv, 'downloadCsv').mockImplementation(() => undefined);
    renderTable();
    await screen.findByText('Item 01');
    await user.click(screen.getByRole('button', { name: /exportar csv/i }));
    await waitFor(() => expect(download).toHaveBeenCalledTimes(1));
    const [fileName, content] = download.mock.calls[0]!;
    expect(fileName).toBe('prueba');
    const lines = content.replace(/^\uFEFF/, '').trim().split('\r\n');
    expect(lines[0]).toBe('Nombre;Monto'); // es-CO: decimal "," → columnas con ";"
    expect(lines).toHaveLength(26);
    expect(lines[1]).toBe('Item 01;1,50');
  });

  it('"Exportar todo" pide al servidor un trabajo con los filtros de la tabla, sin recorrer las páginas', async () => {
    const user = userEvent.setup();
    const requests: { url: string; body: unknown; key: string | null }[] = [];
    vi.spyOn(globalThis, 'fetch').mockImplementation(async (input) => {
      const request = input as Request;
      requests.push({ url: request.url, body: JSON.parse(await request.text()) as unknown, key: request.headers.get('Idempotency-Key') });
      return new Response(JSON.stringify({ id: 'x-1', status: 'queued' }), { status: 202, headers: { 'Content-Type': 'application/json' } });
    });
    const fetchPage = createSource();
    renderWithProviders(
      <DataTable
        caption="Prueba"
        columns={columns}
        queryKey={['test', Math.random()]}
        fetchPage={fetchPage}
        getRowId={(r) => r.id}
        serverExport={{ list: 'test.items', parameters: (filters) => ({ search: filters['q'] ?? '' }) }}
      />,
    );
    await screen.findByText('Item 01');
    await user.type(screen.getByRole('searchbox', { name: /buscar/i }), 'Item 2');
    await waitFor(() => expect(fetchPage).toHaveBeenLastCalledWith(expect.objectContaining({ filters: { q: 'Item 2' } }), expect.anything()));
    const pagesRead = fetchPage.mock.calls.length;
    await user.click(screen.getByRole('button', { name: 'Exportar todo (Excel)' }));

    await waitFor(() => expect(toastStore.get().map((t) => t.title)).toContain('Exportación en curso'));
    expect(requests).toHaveLength(1);
    expect(requests[0]!.url).toMatch(/\/api\/v1\/exports$/);
    expect(requests[0]!.body).toEqual({ list: 'test.items', format: 'xlsx', parameters: { search: 'Item 2' } });
    expect(requests[0]!.key).toBeTruthy();
    expect(fetchPage.mock.calls.length).toBe(pagesRead);
  });

  it('atajos: "]" página siguiente, "[" anterior y "/" enfoca la búsqueda', async () => {
    const user = userEvent.setup();
    renderTable();
    await screen.findByText('Item 01');
    await user.keyboard(']');
    expect(await screen.findByText('Item 11')).toBeInTheDocument();
    await user.keyboard('[[');
    expect(await screen.findByText('Item 01')).toBeInTheDocument();
    await user.keyboard('/');
    expect(screen.getByRole('searchbox', { name: /buscar/i })).toHaveFocus();
  });

  it('muestra el error de la Api con opción de reintentar', async () => {
    const user = userEvent.setup();
    const { ApiError } = await import('@/shared/api/problem');
    const fetchPage = vi
      .fn<(q: DataTableQuery) => Promise<CursorPage<Row>>>()
      .mockRejectedValueOnce(new ApiError(403, { code: 'auth.permission_denied' }))
      .mockResolvedValue({ items: rows.slice(0, 2), nextCursor: null });
    renderTable(fetchPage);
    expect(await screen.findByRole('alert')).toHaveTextContent('No tienes el permiso necesario para esta acción.');
    await user.click(screen.getByRole('button', { name: /reintentar/i }));
    expect(await screen.findByText('Item 02')).toBeInTheDocument();
  });

  it('filtra por rango de fechas con atajos, guarda los filtros y los limpia de una vez', async () => {
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(new Date(2026, 11, 17, 10)); // jueves 17 de diciembre
    const user = userEvent.setup();
    const fetchPage = createSource();
    const saved = vi.fn();
    renderWithProviders(
      <DataTable
        caption="Prueba"
        columns={[...columns, { id: 'date', header: 'Fecha', cell: () => '', filter: { type: 'dateRange' } }]}
        queryKey={['test', Math.random()]}
        fetchPage={fetchPage}
        getRowId={(r) => r.id}
        initialFilters={{ dateFrom: '2026-12-01' }}
        onFiltersChange={saved}
      />,
    );
    await screen.findByText('Item 01');
    expect(fetchPage).toHaveBeenLastCalledWith(expect.objectContaining({ filters: { dateFrom: '2026-12-01' } }), expect.anything());
    expect(screen.getByLabelText('Fecha desde')).toHaveValue('2026-12-01');

    await user.click(screen.getByRole('button', { name: 'Esta semana' }));
    await waitFor(() => expect(saved).toHaveBeenLastCalledWith({ dateFrom: '2026-12-14', dateTo: '2026-12-17' }));
    expect(screen.getByRole('button', { name: 'Esta semana' })).toHaveAttribute('aria-pressed', 'true');
    expect(screen.getByLabelText('Fecha hasta')).toHaveAttribute('min', '2026-12-14');

    await user.click(screen.getByRole('button', { name: 'Limpiar filtros' }));
    await waitFor(() => expect(saved).toHaveBeenLastCalledWith({}));
    expect(screen.getByLabelText('Fecha desde')).toHaveValue('');
    expect(screen.queryByRole('button', { name: 'Limpiar filtros' })).not.toBeInTheDocument();
    vi.useRealTimers();
  });

  it('abre la fila con un clic, pero no cuando el clic es en uno de sus botones', async () => {
    const user = userEvent.setup();
    const opened = vi.fn();
    const pressed = vi.fn();
    renderWithProviders(
      <DataTable
        caption="Prueba"
        columns={[
          ...columns,
          {
            id: 'see',
            header: 'Ver',
            cell: (r) => (
              <button
                onClick={() => {
                  pressed(r.id);
                }}
              >
                Ver {r.name}
              </button>
            ),
          },
        ]}
        queryKey={['test', Math.random()]}
        fetchPage={createSource()}
        getRowId={(r) => r.id}
        onRowClick={(r) => {
          opened(r.id);
        }}
      />,
    );
    await user.click(await screen.findByText('Item 02'));
    expect(opened).toHaveBeenLastCalledWith('2');

    await user.click(screen.getByRole('button', { name: 'Ver Item 03' }));
    expect(pressed).toHaveBeenCalledWith('3');
    expect(opened).toHaveBeenCalledTimes(1);
  });

  it('filtra por uno de un maestro: lo busca al escribir, se elige con el teclado y se quita', async () => {
    const user = userEvent.setup();
    const fetchPage = createSource();
    const people = [
      { id: 'c-1', label: 'Ana Pérez · 1020' },
      { id: 'c-2', label: 'Comercial Uno · 900' },
    ];
    const choices = vi.fn((q: DataTableQuery) =>
      Promise.resolve({
        items: people.filter((p) => p.label.toLowerCase().includes((q.filters['q'] ?? '').toLowerCase())),
        nextCursor: null,
      }),
    );
    renderWithProviders(
      <DataTable
        caption="Prueba"
        columns={[
          ...columns,
          {
            id: 'customer',
            header: 'Cliente',
            cell: () => '',
            filter: {
              type: 'choice',
              source: {
                queryKey: ['people', Math.random()],
                fetchPage: choices,
                labelOf: (id) => Promise.resolve(people.find((p) => p.id === id)!.label),
              },
            },
          },
        ]}
        queryKey={['test', Math.random()]}
        fetchPage={fetchPage}
        getRowId={(r) => r.id}
      />,
    );
    await screen.findByText('Item 01');

    const box = screen.getByRole('combobox', { name: 'Cliente' });
    await user.type(box, 'comer');
    expect(await screen.findByRole('option', { name: 'Comercial Uno · 900' })).toBeVisible();
    await waitFor(() => expect(screen.queryByRole('option', { name: /Ana/ })).not.toBeInTheDocument());
    await user.keyboard('{ArrowDown}{Enter}');

    await waitFor(() =>
      expect(fetchPage).toHaveBeenLastCalledWith(expect.objectContaining({ filters: { customer: 'c-2' } }), expect.anything()),
    );
    expect(await screen.findByText('Comercial Uno · 900')).toBeVisible();

    await user.click(screen.getByRole('button', { name: 'Quitar el filtro de Cliente' }));
    await waitFor(() => expect(fetchPage).toHaveBeenLastCalledWith(expect.objectContaining({ filters: {} }), expect.anything()));
    expect(screen.getByRole('combobox', { name: 'Cliente' })).toHaveValue('');
  });
});
