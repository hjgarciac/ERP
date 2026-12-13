import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import type { User } from './api';
import type { AccessCatalog, Role, UserRole } from './rolesApi';
import type { CurrentIdentity } from '@/shared/auth/me';
import { mockApi, problem, renderApp } from '@/test/app';

const me: CurrentIdentity = {
  userId: 'sub-1',
  tenantId: 't-1',
  username: 'ana@example.com',
  email: 'ana@example.com',
  displayName: 'Ana Pérez',
  language: 'es-CO',
  timeZone: 'America/Bogota',
  permissions: ['identity.users.read', 'identity.roles.read', 'identity.roles.manage', 'identity.roles.assign'],
  modules: ['platform', 'identity'],
  features: [],
  flags: [],
};

const permission = (name: string, module: string) => ({
  name,
  module,
  descriptionKey: `permissions.${name}`,
  includedInPlan: module !== 'catalog',
  administersTenant: module === 'identity',
});

const catalog: AccessCatalog = {
  permissions: [
    permission('catalog.products.read', 'catalog'),
    permission('catalog.products.write', 'catalog'),
    permission('identity.roles.assign', 'identity'),
    permission('identity.roles.read', 'identity'),
    permission('identity.users.read', 'identity'),
  ],
  limits: [
    { key: 'discount.max_percent', kind: 'percent', descriptionKey: 'limits.discount.max_percent' },
    { key: 'approval.max_amount', kind: 'amount', descriptionKey: 'limits.approval.max_amount' },
  ],
};

const seller = { id: 'r-seller', templateKey: 'seller', name: 'seller', description: null, permissionCount: 1 };
const administrator = { ...seller, id: 'r-admin', templateKey: 'administrator', name: 'administrator' };
const cashier: Role = {
  id: 'r-1',
  templateKey: null,
  name: 'Cajero',
  description: null,
  permissions: ['catalog.products.read'],
  limits: [{ key: 'approval.max_amount', maximum: '500.0000', currency: 'COP' }],
  version: 7,
};

const luis: User = {
  id: 'u-2',
  email: 'luis@example.com',
  firstName: 'Luis',
  lastName: 'Gómez',
  displayName: 'Luis Gómez',
  status: 'active',
  language: 'es-CO',
  timeZone: 'America/Bogota',
  isAdministrator: false,
  syncStatus: 'synced',
  syncError: null,
  invitationSentAt: null,
  activatedAt: null,
  blockedAt: null,
};

describe('roles', () => {
  it('lista los del tenant y los predefinidos, estos con su nombre traducido', async () => {
    mockApi(me, {
      'GET /identity/roles': () => [200, { items: [{ ...cashier, permissionCount: 1 }], nextCursor: null }],
      'GET /identity/roles/predefined': () => [200, { items: [administrator, seller] }],
    });
    renderApp('/admin/roles');

    expect(await screen.findByRole('link', { name: 'Cajero' })).toHaveAttribute('href', '/admin/roles/r-1');
    expect(await screen.findByRole('link', { name: 'Vendedor' })).toHaveAttribute('href', '/admin/roles/r-seller');
  });

  it('la matriz agrupa por módulo y guarda permisos y restricciones con la versión leída', async () => {
    let sent: unknown;
    mockApi(me, {
      'GET /identity/permissions': () => [200, catalog],
      'GET /identity/roles/r-1': () => [200, cashier],
      'PUT /identity/roles/r-1': ({ body }) => {
        sent = body;
        return [200, { ...cashier, ...(body as object), version: 8 }];
      },
    });
    renderApp('/admin/roles/r-1');

    const products = within((await screen.findByRole('checkbox', { name: 'Todos los permisos de Catálogo' })).closest('table')!);
    expect(products.getByRole('checkbox', { name: 'Consultar productos' })).toBeChecked();
    expect(products.getByRole('checkbox', { name: 'Todos los permisos de Catálogo' })).toBePartiallyChecked();
    expect(products.getByText('No incluido en tu plan')).toBeInTheDocument();

    await userEvent.click(products.getByRole('checkbox', { name: 'Todos los permisos de Catálogo' }));
    await userEvent.click(screen.getByRole('checkbox', { name: 'Consultar usuarios' }));
    await userEvent.type(screen.getByLabelText('Descuento máximo (%)'), '12.5');
    await userEvent.clear(screen.getByLabelText('Monto máximo de aprobación'));
    await userEvent.click(screen.getByRole('button', { name: 'Guardar' }));

    await waitFor(() => expect(sent).toBeDefined());
    expect(sent).toEqual({
      name: 'Cajero',
      description: null,
      permissions: ['catalog.products.read', 'catalog.products.write', 'identity.users.read'],
      limits: [{ key: 'discount.max_percent', maximum: '12.5', currency: null }],
      version: 7,
    });
  });

  it('un importe que no cabe en un number se guarda sin perder un decimal', async () => {
    let sent: unknown;
    const exact = { key: 'approval.max_amount', maximum: '123456789012345.6789', currency: 'COP' };
    mockApi(me, {
      'GET /identity/permissions': () => [200, catalog],
      'GET /identity/roles/r-1': () => [200, { ...cashier, limits: [exact] }],
      'PUT /identity/roles/r-1': ({ body }) => {
        sent = body;
        return [200, { ...cashier, ...(body as object), version: 8 }];
      },
    });
    renderApp('/admin/roles/r-1');

    expect(await screen.findByLabelText('Monto máximo de aprobación')).toHaveDisplayValue(exact.maximum);
    await userEvent.click(screen.getByRole('button', { name: 'Guardar' }));

    await waitFor(() => expect(sent).toMatchObject({ limits: [exact] }));
  });

  it('un rol predefinido no se edita: se duplica con su contenido', async () => {
    let sent: unknown;
    const role: Role = { ...cashier, id: 'r-seller', templateKey: 'seller', name: 'seller', limits: [], version: 0 };
    mockApi(me, {
      'GET /identity/permissions': () => [200, catalog],
      'GET /identity/roles/r-seller': () => [200, role],
      'GET /identity/roles/r-1': () => [200, cashier],
      'POST /identity/roles': ({ body }) => {
        sent = body;
        return [201, cashier];
      },
    });
    const router = renderApp('/admin/roles/r-seller');

    expect(await screen.findByRole('checkbox', { name: 'Consultar productos' })).toBeDisabled();
    expect(screen.queryByRole('button', { name: 'Guardar' })).not.toBeInTheDocument();
    await userEvent.click(await screen.findByRole('link', { name: 'Duplicar' }));

    expect(await screen.findByLabelText('Nombre')).toHaveValue('Copia de Vendedor');
    expect(screen.getByRole('checkbox', { name: 'Consultar productos' })).toBeChecked();
    await userEvent.click(screen.getByRole('button', { name: 'Guardar' }));

    await waitFor(() => expect(router.state.location.pathname).toBe('/admin/roles/r-1'));
    expect(sent).toMatchObject({ name: 'Copia de Vendedor', permissions: ['catalog.products.read'] });
  });

  it('explica por qué no se puede guardar', async () => {
    mockApi(me, {
      'GET /identity/permissions': () => [200, catalog],
      'POST /identity/roles': () => problem(403, 'identity.role.exceeds_own_access'),
    });
    renderApp('/admin/roles/new');

    await userEvent.type(await screen.findByLabelText('Nombre'), 'Jefe');
    await userEvent.click(await screen.findByRole('button', { name: 'Guardar' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('No puedes dar más acceso del que tienes.');
  });

  it('sin permiso de administrar, el rol solo se consulta', async () => {
    mockApi(
      { ...me, permissions: ['identity.roles.read'] },
      { 'GET /identity/permissions': () => [200, catalog], 'GET /identity/roles/r-1': () => [200, cashier] },
    );
    renderApp('/admin/roles/r-1');

    expect(await screen.findByLabelText('Nombre')).toBeDisabled();
    expect(screen.queryByRole('button', { name: 'Guardar' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Eliminar' })).not.toBeInTheDocument();
  });
});

describe('roles de un usuario', () => {
  it('asigna un rol en una sucursal y lo quita tras confirmar', async () => {
    const branch = '01900000-0000-7000-8000-00000000000a';
    let items: UserRole[] = [];
    const calls = mockApi(me, {
      'GET /organization/context': () => [
        200,
        {
          companies: [{ id: 'c-1', legalName: 'Empresa Uno', baseCurrency: 'COP', isActive: true }],
          branches: [
            { id: branch, companyId: 'c-1', code: 'NOR', name: 'Norte', timeZone: 'America/Bogota', isActive: true },
            { id: 'b-2', companyId: 'c-1', code: 'ANT', name: 'Antigua', timeZone: 'America/Bogota', isActive: false },
          ],
          warehouses: [],
        },
      ],
      'GET /identity/users/u-2': () => [200, luis],
      'GET /identity/users/u-2/roles': () => [200, { items }],
      'GET /identity/roles': () => [200, { items: [], nextCursor: null }],
      'GET /identity/roles/predefined': () => [200, { items: [administrator, seller] }],
      'POST /identity/users/u-2/roles': ({ body }) => {
        expect(body).toEqual({ roleId: 'r-seller', scopeKind: 'branch', scopeId: branch });
        items = [{ id: 'a-1', roleId: 'r-seller', templateKey: 'seller', roleName: 'seller', scopeKind: 'branch', scopeId: branch }];
        return [201, items[0]];
      },
      'DELETE /identity/users/u-2/roles/a-1': () => {
        items = [];
        return [204];
      },
    });
    renderApp('/admin/users/u-2');

    await userEvent.click(await screen.findByRole('button', { name: 'Asignar rol' }));
    const dialog = within(await screen.findByRole('dialog', { name: 'Asignar rol' }));
    await userEvent.selectOptions(await dialog.findByLabelText('Rol'), 'Administrador');
    expect(dialog.getByLabelText('Alcance')).toBeDisabled();
    await userEvent.selectOptions(dialog.getByLabelText('Rol'), 'Vendedor');
    await userEvent.selectOptions(dialog.getByLabelText('Alcance'), 'Sucursal');
    expect(dialog.getByRole('button', { name: 'Asignar' })).toBeDisabled();
    expect(dialog.queryByRole('option', { name: /Antigua/ })).not.toBeInTheDocument();
    await userEvent.selectOptions(dialog.getByLabelText('Sucursal'), 'Empresa Uno · Norte');
    await userEvent.click(dialog.getByRole('button', { name: 'Asignar' }));

    await userEvent.click(await screen.findByRole('button', { name: 'Quitar Vendedor (Sucursal: Empresa Uno · Norte)' }));
    expect(calls).not.toContain('DELETE /identity/users/u-2/roles/a-1');
    await userEvent.click(within(await screen.findByRole('dialog')).getByRole('button', { name: 'Quitar' }));
    expect(await screen.findByText('Sin roles: solo puede ver su propia cuenta.')).toBeInTheDocument();
  });
});
