import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { permissions, type Certificate, type CertificateDetail, type PendingCertificate } from './api';
import type { CurrentIdentity } from '@/shared/auth/me';
import { mockApi, problem, renderApp, type Handler } from '@/test/app';
import { toastStore } from '@/shared/ui/toast-store';

const toasts = () => toastStore.get().map((x) => x.title);

const me: CurrentIdentity = {
  userId: 'sub-1',
  tenantId: 't-1',
  username: 'compras@example.com',
  email: 'compras@example.com',
  displayName: 'Compras',
  language: 'es-CO',
  timeZone: 'America/Bogota',
  permissions: Object.values(permissions),
  modules: ['purchasing'],
  features: [],
  flags: [],
};

const contextWith = (usesCertificates: boolean): Handler => () => [
  200,
  {
    companies: [{ id: 'c-1', legalName: 'Empresa', baseCurrency: 'USD', isActive: true, usesCertificates }],
    branches: [{ id: 'b-1', companyId: 'c-1', code: 'PPAL', name: 'Principal', timeZone: 'America/Bogota', isActive: true }],
    warehouses: [{ id: 'w-a', branchId: 'b-1', code: 'A1', name: 'Principal', type: 'normal', isActive: true }],
  },
];

const certificate: Certificate = {
  id: 'k-1', status: 'issued', companyId: 'c-1', branchId: 'b-1', supplierId: 's-1', supplierName: 'Lácteos del Valle', number: '20261200000001',
  date: '2026-12-18', taxCode: 'wh_a', currency: 'USD', total: '90', hasPdf: true, rowVersion: 5,
};
const detail = (header: Partial<Certificate> = {}, statusReason: string | null = null): CertificateDetail => ({
  header: { ...certificate, ...header },
  notes: null,
  statusReason,
  voidedAt: null,
  lines: [
    {
      lineNumber: 1, documentId: 'd-1', documentType: 'purchasing.invoice', documentNumber: 'F-10', controlNumber: '00-123', documentDate: '2026-12-10',
      documentTotal: '1160', taxBase: '160', rate: '75', withheld: '120',
    },
    {
      lineNumber: 2, documentId: 'd-2', documentType: 'purchasing.credit_note', documentNumber: 'NC-2', controlNumber: null, documentDate: '2026-12-11',
      documentTotal: '-290', taxBase: '-40', rate: '75', withheld: '-30',
    },
  ],
});
const pending = (id: string, number: string, withheld: string): PendingCertificate => ({
  documentId: id, documentType: 'purchasing.invoice', companyId: 'c-1', branchId: 'b-1', supplierId: 's-1', supplierName: 'Lácteos del Valle', number,
  controlNumber: null, date: '2026-12-10', currency: 'USD', taxes: [{ taxCode: 'wh_a', withheld }],
});

const suppliers: Handler = () => [200, { items: [{ id: 's-1', displayName: 'Lácteos del Valle', idNumber: '800200' }], nextCursor: null }];
const options = (...taxes: { code: string; name: string }[]): Handler => () => [200, { companies: taxes.length ? [{ companyId: 'c-1', taxes }] : [] }];

const base: Record<string, Handler> = {
  'GET /organization/context': contextWith(true),
  'GET /parties': suppliers,
  'GET /purchasing/withholding-certificates/options': options({ code: 'wh_a', name: 'Retención A' }, { code: 'wh_b', name: 'Retención B' }),
  'GET /purchasing/withholding-certificates': () => [200, { items: [certificate], nextCursor: null }],
};

const page = '/purchasing/withholding-certificates';

describe('Comprobantes de retención', () => {
  it('certifica los documentos que se dejan marcados', async () => {
    const posted: { body: unknown; key: boolean }[] = [];
    const calls = mockApi(me, {
      ...base,
      'GET /purchasing/withholding-certificates/pending': () => [200, { items: [pending('d-1', 'F-10', '120'), pending('d-3', 'F-11', '60')], nextCursor: null }],
      'POST /purchasing/withholding-certificates': ({ body, key }) => {
        posted.push({ body, key: key !== null });
        return [201, detail()];
      },
    });
    const user = userEvent.setup();
    renderApp(page);

    await user.click(await screen.findByRole('button', { name: 'Nuevo comprobante' }, { timeout: 15_000 }));
    const dialog = within(screen.getByRole('dialog'));
    const submit = dialog.getByRole('button', { name: 'Emitir comprobante' });
    expect(submit).toBeDisabled();
    await dialog.findByRole('option', { name: 'Lácteos del Valle · 800200' });
    await user.selectOptions(dialog.getByLabelText('Proveedor'), 's-1');
    await user.click(await dialog.findByLabelText('Factura F-11'));
    await user.click(submit);

    await waitFor(() => expect(toasts()).toContain('Comprobante 20261200000001 emitido.'));
    expect(posted).toEqual([{ body: { branchId: 'b-1', supplierId: 's-1', taxCode: 'wh_a', documentIds: ['d-1'], notes: null }, key: true }]);
    expect(calls.some((c) => c.includes('/pending?') && c.includes('taxCode=wh_a') && c.includes('supplierId=s-1') && c.includes('branchId=b-1'))).toBe(true);
  });

  it('muestra por qué no se pudo emitir y no cierra el formulario', async () => {
    mockApi(me, {
      ...base,
      'GET /purchasing/withholding-certificates/pending': () => [200, { items: [pending('d-1', 'F-10', '120')], nextCursor: null }],
      'POST /purchasing/withholding-certificates': () => problem(409, 'purchasing.certificate.already_certified'),
    });
    const user = userEvent.setup();
    renderApp(page);

    await user.click(await screen.findByRole('button', { name: 'Nuevo comprobante' }, { timeout: 15_000 }));
    const dialog = within(screen.getByRole('dialog'));
    await dialog.findByRole('option', { name: 'Lácteos del Valle · 800200' });
    await user.selectOptions(dialog.getByLabelText('Proveedor'), 's-1');
    await dialog.findByLabelText('Factura F-10');
    await user.click(dialog.getByRole('button', { name: 'Emitir comprobante' }));

    expect(await dialog.findByText('Uno de los documentos ya está en otro comprobante vigente.')).toBeVisible();
  });

  it('abre el detalle con la nota que resta y lo anula con su motivo', async () => {
    let sent: unknown;
    let voided = false;
    mockApi(me, {
      ...base,
      'GET /purchasing/withholding-certificates/k-1': () => [200, voided ? detail({ status: 'voided' }, 'Fecha errada') : detail()],
      'POST /purchasing/withholding-certificates/k-1/void': ({ body }) => {
        sent = body;
        voided = true;
        return [200, detail({ status: 'voided' }, 'Fecha errada')];
      },
    });
    const user = userEvent.setup();
    renderApp(page);

    await user.click(await screen.findByRole('button', { name: '20261200000001' }, { timeout: 15_000 }));
    const dialog = within(screen.getByRole('dialog'));
    expect(await dialog.findByText('Nota crédito NC-2')).toBeVisible();
    expect(dialog.getByText('00-123')).toBeVisible();
    expect(dialog.getByText('Retención A')).toBeVisible();
    expect(dialog.getByRole('button', { name: 'Descargar PDF' })).toBeVisible();

    await user.click(dialog.getByRole('button', { name: 'Anular' }));
    expect(dialog.getByRole('button', { name: 'Confirmar anulación' })).toBeDisabled();
    await user.type(dialog.getByLabelText('Motivo de la anulación'), 'Fecha errada');
    await user.click(dialog.getByRole('button', { name: 'Confirmar anulación' }));

    expect(await dialog.findByText('Anulado: Fecha errada')).toBeVisible();
    expect(sent).toEqual({ reason: 'Fecha errada', rowVersion: 5 });
    expect(dialog.queryByRole('button', { name: 'Anular' })).toBeNull();
  });

  it('solo con permiso de consulta no ofrece emitir ni anular', async () => {
    mockApi({ ...me, permissions: [permissions.certificateRead] }, { ...base, 'GET /purchasing/withholding-certificates/k-1': () => [200, detail()] });
    const user = userEvent.setup();
    renderApp(page);

    await user.click(await screen.findByRole('button', { name: '20261200000001' }, { timeout: 15_000 }));
    await screen.findByText('Nota crédito NC-2');
    expect(screen.queryByRole('button', { name: 'Anular' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Nuevo comprobante', hidden: true })).toBeNull();
  });

  it('una empresa cuyo país no los usa lo dice y no ofrece emitir', async () => {
    mockApi(me, {
      ...base,
      'GET /purchasing/withholding-certificates/options': options(),
      'GET /purchasing/withholding-certificates': () => [200, { items: [], nextCursor: null }],
    });
    renderApp(page);

    expect(await screen.findByText('La empresa activa no entrega comprobantes de retención.', {}, { timeout: 15_000 })).toBeVisible();
    expect(screen.queryByRole('button', { name: 'Nuevo comprobante' })).toBeNull();
  });
});

describe('Número de control de la factura del proveedor', () => {
  it.each([true, false])('la compra directa lo pide solo donde se usa (%s)', async (used) => {
    mockApi(me, { ...base, 'GET /organization/context': contextWith(used) });
    renderApp('/purchasing/invoices/new');

    expect(await screen.findByLabelText('N.º factura del proveedor', {}, { timeout: 15_000 })).toBeVisible();
    if (used) expect(await screen.findByLabelText('N.º de control')).toBeVisible();
    else expect(screen.queryByLabelText('N.º de control')).toBeNull();
  });
});
