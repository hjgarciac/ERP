import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { permissions, type OpenItem, type Withholding, type WithholdingDetail } from './api';
import type { CurrentIdentity } from '@/shared/auth/me';
import { mockApi, problem, renderApp, type Handler } from '@/test/app';
import { toastStore } from '@/shared/ui/toast-store';

const toasts = () => toastStore.get().map((x) => x.title);

const me: CurrentIdentity = {
  userId: 'sub-1',
  tenantId: 't-1',
  username: 'cartera@example.com',
  email: 'cartera@example.com',
  displayName: 'Cartera',
  language: 'es-CO',
  timeZone: 'America/Bogota',
  permissions: Object.values(permissions),
  modules: ['receivables'],
  features: [],
  flags: [],
};

const item = (over: Partial<OpenItem>): OpenItem => ({
  id: 'i-1', side: 'receivable', nature: 'charge', companyId: 'c-1', branchId: 'b-1', partyId: 'p-1', sourceType: 'sales.invoice', sourceId: 'd-1',
  number: 'FAC-1', documentDate: '2026-12-01', dueDate: '2026-12-31', currency: 'USD', amount: '116', applied: '0', balance: '116', baseCurrency: 'USD',
  baseAmount: '116', baseApplied: '0', indexed: false, documentCurrency: null, cancelled: false, partyName: 'Tienda La 14', ...over,
});

const withholding: Withholding = {
  id: 'h-1', status: 'registered', companyId: 'c-1', branchId: 'b-1', partyId: 'p-1', partyName: 'Tienda La 14', taxCode: 'wh_a', number: 'C-45',
  certificateDate: '2026-12-15', postingDate: '2026-12-18', currency: 'USD', amount: '12.5',
};
const detail = (header: Partial<Withholding> = {}, voidReason: string | null = null): WithholdingDetail => ({
  header: { ...withholding, ...header },
  openItemId: 'i-9',
  notes: null,
  voidedAt: null,
  voidReason,
  lines: [{ lineNumber: 1, itemId: 'i-1', documentType: 'sales.invoice', documentId: 'd-1', documentNumber: 'FAC-1', documentDate: '2026-12-01', taxBase: '16', amount: '12.5' }],
});

const base: Record<string, Handler> = {
  'GET /organization/context': () => [
    200,
    {
      companies: [{ id: 'c-1', legalName: 'Empresa', baseCurrency: 'USD', isActive: true, usesCertificates: true }],
      branches: [{ id: 'b-1', companyId: 'c-1', code: 'PPAL', name: 'Principal', timeZone: 'America/Bogota', isActive: true }],
      warehouses: [],
    },
  ],
  'GET /parties': () => [200, { items: [{ id: 'p-1', displayName: 'Tienda La 14', idNumber: '900500' }], nextCursor: null }],
  'GET /receivables/withholdings/options': () => [200, { companies: [{ companyId: 'c-1', taxes: [{ code: 'wh_a', name: 'Retención A' }] }] }],
  'GET /receivables/withholdings': () => [200, { items: [withholding], nextCursor: null }],
  'GET /receivables/receivable/items': () => [
    200,
    { items: [item({}), item({ id: 'i-2', number: 'FAC-2' }), item({ id: 'i-3', number: 'FAC-3', branchId: 'b-2' }), item({ id: 'i-4', number: 'RC-4', nature: 'credit' })], nextCursor: null },
  ],
};

const page = '/receivables/withholdings';

async function openForm(user: ReturnType<typeof userEvent.setup>) {
  await user.click(await screen.findByRole('button', { name: 'Registrar comprobante' }, { timeout: 15_000 }));
  const dialog = within(screen.getByRole('dialog'));
  await dialog.findByRole('option', { name: 'Tienda La 14 · 900500' });
  await user.selectOptions(dialog.getByLabelText('Cliente'), 'p-1');
  await dialog.findByLabelText('Base de FAC-1');
  return dialog;
}

describe('Retenciones recibidas', () => {
  it('registra lo retenido en las facturas que se escriben, sin ofrecer abonos ni facturas de otra sucursal', async () => {
    const posted: { body: unknown; key: boolean }[] = [];
    mockApi(me, {
      ...base,
      'POST /receivables/withholdings': ({ body, key }) => {
        posted.push({ body, key: key !== null });
        return [201, detail()];
      },
    });
    const user = userEvent.setup();
    renderApp(page);
    const dialog = await openForm(user);
    expect(dialog.queryByLabelText('Base de FAC-3')).toBeNull();
    expect(dialog.queryByLabelText('Base de RC-4')).toBeNull();

    await user.type(dialog.getByLabelText('N.º del comprobante'), 'C-45');
    const date = dialog.getByLabelText('Fecha del comprobante');
    await user.clear(date);
    await user.type(date, '2026-12-15');
    await user.type(dialog.getByLabelText('Base de FAC-1'), '16');
    const submit = dialog.getByRole('button', { name: 'Registrar comprobante' });
    expect(submit).toBeDisabled();
    await user.type(dialog.getByLabelText('Retenido en FAC-1'), '12,5');
    await user.click(submit);

    await waitFor(() => expect(toasts()).toContain('Comprobante C-45 registrado.'));
    expect(posted).toEqual([
      {
        body: {
          branchId: 'b-1', partyId: 'p-1', taxCode: 'wh_a', number: 'C-45', certificateDate: '2026-12-15',
          lines: [{ itemId: 'i-1', taxBase: '16', amount: '12.5' }], notes: null,
        },
        key: true,
      },
    ]);
  });

  it('avisa si lo retenido supera la base o el saldo, y explica un número repetido', async () => {
    mockApi(me, { ...base, 'POST /receivables/withholdings': () => problem(409, 'receivables.withholding.number_taken', { args: { number: 'C-45' } }) });
    const user = userEvent.setup();
    renderApp(page);
    const dialog = await openForm(user);
    await user.type(dialog.getByLabelText('N.º del comprobante'), 'C-45');
    await user.type(dialog.getByLabelText('Base de FAC-1'), '16');
    const amount = dialog.getByLabelText('Retenido en FAC-1');
    await user.type(amount, '20');
    expect(dialog.getByText('Supera la base.')).toBeVisible();
    await user.clear(amount);
    await user.type(amount, '200');
    expect(dialog.getByText('Supera el saldo.')).toBeVisible();
    expect(dialog.getByRole('button', { name: 'Registrar comprobante' })).toBeDisabled();

    await user.clear(amount);
    await user.type(amount, '12');
    await user.click(dialog.getByRole('button', { name: 'Registrar comprobante' }));
    expect(await dialog.findByText('Ya está registrado un comprobante de ese cliente con el número C-45.')).toBeVisible();
  });

  it('anula un comprobante con su motivo', async () => {
    let sent: unknown;
    let voided = false;
    mockApi(me, {
      ...base,
      'GET /receivables/withholdings/h-1': () => [200, voided ? detail({ status: 'voided' }, 'Era de otro') : detail()],
      'POST /receivables/withholdings/h-1/void': ({ body }) => {
        sent = body;
        voided = true;
        return [200, detail({ status: 'voided' }, 'Era de otro')];
      },
    });
    const user = userEvent.setup();
    renderApp(page);

    await user.click(await screen.findByRole('button', { name: 'C-45' }, { timeout: 15_000 }));
    const dialog = within(screen.getByRole('dialog'));
    expect(await dialog.findByText(/Factura de venta FAC-1/)).toBeVisible();
    await user.click(dialog.getByRole('button', { name: 'Anular' }));
    await user.type(dialog.getByLabelText('Motivo de la anulación'), 'Era de otro');
    await user.click(dialog.getByRole('button', { name: 'Confirmar anulación' }));

    expect(await dialog.findByText('Anulado: Era de otro')).toBeVisible();
    expect(sent).toEqual({ reason: 'Era de otro' });
  });

  it('solo con permiso de consulta no ofrece registrar ni anular', async () => {
    mockApi({ ...me, permissions: [permissions.withholdingRead] }, { ...base, 'GET /receivables/withholdings/h-1': () => [200, detail()] });
    const user = userEvent.setup();
    renderApp(page);

    await user.click(await screen.findByRole('button', { name: 'C-45' }, { timeout: 15_000 }));
    await screen.findByText(/Factura de venta FAC-1/);
    expect(screen.queryByRole('button', { name: 'Anular' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Registrar comprobante', hidden: true })).toBeNull();
  });
});
