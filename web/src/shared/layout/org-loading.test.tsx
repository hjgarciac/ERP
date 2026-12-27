import { screen, waitFor } from '@testing-library/react';
import type { CurrentIdentity } from '@/shared/auth/me';
import { permissions as fiscal } from '@/features/fiscal/api';
import { permissions as organization } from '@/features/organization/api';
import { permissions as purchasing } from '@/features/purchasing/api';
import { permissions as receivables } from '@/features/receivables/api';
import { permissions as sales } from '@/features/sales/api';
import { mockApi, problem, renderApp, type Handler } from '@/test/app';

const me: CurrentIdentity = {
  userId: 'sub-1',
  tenantId: 't-1',
  username: 'ana@example.com',
  email: 'ana@example.com',
  displayName: 'Ana',
  language: 'es-CO',
  timeZone: 'America/Bogota',
  permissions: [fiscal, organization, purchasing, receivables, sales].flatMap((x) => Object.values(x)),
  modules: [],
  features: [],
  flags: [],
};

const context = {
  companies: [{ id: 'c-1', legalName: 'Empresa', baseCurrency: 'COP', isActive: true }],
  branches: [{ id: 'b-1', companyId: 'c-1', code: 'BOG', name: 'Bogotá', timeZone: 'America/Bogota', isActive: true }],
  warehouses: [],
};
const empty: Handler = () => [200, { items: [], nextCursor: null }];

/** Pantalla, la lista que pide y con qué filtro. */
const lists: [path: string, list: string, filter: string][] = [
  ['/purchasing/pending-receipts', '/purchasing/orders/pending-receipts', 'branchId=b-1'],
  ['/purchasing/orders', '/purchasing/orders', 'branchId=b-1'],
  ['/receivables/receivable', '/receivables/receivable/items', 'branchId=b-1'],
  ['/receivables/receipts', '/receivables/receipts', 'branchId=b-1'],
  ['/receivables/cash-sessions', '/receivables/cash-sessions', 'branchId=b-1'],
  ['/receivables/cash-registers', '/receivables/cash-registers', 'branchId=b-1'],
  ['/sales/invoices', '/sales/invoices', 'branchId=b-1'],
  ['/admin/warehouses', '/organization/warehouses', 'branchId=b-1'],
  ['/admin/numbering', '/organization/numbering-series', 'branchId=b-1'],
  ['/fiscal/documents', '/localization/fiscal/documents', 'companyId=c-1'],
];

const others: Record<string, Handler> = {
  'GET /currencies/rate-types': () => [200, { items: [], sources: [], currencies: ['COP'] }],
  'GET /parties': empty,
  'GET /localization/fiscal/providers/used': () => [200, []],
};

describe('Listas de la sucursal activa', () => {
  it.each(lists)('%s espera a saber la sucursal en vez de pedir antes la lista de todas', async (path, list, filter) => {
    let arrive = () => {};
    const arrived = new Promise<void>((resolve) => (arrive = resolve));
    const calls = mockApi(me, {
      ...others,
      [`GET ${list}`]: empty,
      'GET /organization/context': async () => {
        await arrived;
        return [200, context];
      },
    });
    const asked = () => calls.filter((c) => c.split('?')[0] === `GET ${list}`);
    renderApp(path);

    expect(await screen.findByRole('table')).toBeInTheDocument();
    expect(asked()).toEqual([]);

    arrive();
    await waitFor(() => expect(asked()).toHaveLength(1));
    expect(asked()[0]).toContain(filter);
  });

  it('si no se puede saber la sucursal, la lista se muestra igual', async () => {
    const calls = mockApi(me, { ...others, 'GET /purchasing/orders': empty, 'GET /organization/context': () => problem(403, 'forbidden') });
    renderApp('/purchasing/orders');
    await waitFor(() => expect(calls.some((c) => c.startsWith('GET /purchasing/orders'))).toBe(true));
  });
});
