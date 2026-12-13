import { createEvent, fireEvent, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import type { MenuSetting } from './api';
import { moveTo, toDefaults, toRequest } from './menuDraft';
import type { CurrentIdentity } from '@/shared/auth/me';
import { toastStore } from '@/shared/ui/toast-store';
import { mockApi, problem, renderApp } from '@/test/app';

const me: CurrentIdentity = {
  userId: 'sub-1',
  tenantId: 't-1',
  username: 'ana@example.com',
  email: 'ana@example.com',
  displayName: 'Ana Pérez',
  language: 'es-CO',
  timeZone: 'America/Bogota',
  permissions: ['platform.menu.manage'],
  modules: ['platform'],
  features: [],
  flags: [],
};

const setting = (code: string, defaultLabel: string, parentCode: string | null, defaultPosition: number, extra: Partial<MenuSetting> = {}): MenuSetting => ({
  code,
  parentCode,
  icon: 'circle',
  route: parentCode === null ? null : `/${code}`,
  defaultLabel,
  label: null,
  hidden: false,
  canHide: true,
  defaultPosition,
  ...extra,
});

const items = [
  setting('sales', 'Ventas', null, 0),
  setting('orders', 'Pedidos', 'sales', 0),
  setting('quotes', 'Cotizaciones', 'sales', 1),
  setting('returns', 'Devoluciones', 'sales', 2),
  setting('admin', 'Administración', null, 1, { canHide: false }),
  setting('menu', 'Menú', 'admin', 0, { canHide: false }),
];

/** Arrastre como lo emite el navegador: jsdom no trae DataTransfer. */
function drag(from: string, to: string) {
  const dataTransfer = { effectAllowed: '', setData: vi.fn(), setDragImage: vi.fn() };
  const handle = screen.getByTestId(`menu-row-${from}`).firstElementChild!;
  const target = screen.getByTestId(`menu-row-${to}`);
  fireEvent.dragStart(handle, { dataTransfer });
  const over = createEvent.dragOver(target, { dataTransfer });
  fireEvent(target, over);
  if (over.defaultPrevented) fireEvent.drop(target, { dataTransfer });
  fireEvent.dragEnd(handle, { dataTransfer });
  return over.defaultPrevented;
}

const order = (group: string) =>
  within(screen.getByRole('list', { name: group }))
    .getAllByRole('textbox')
    .map((input) => input.getAttribute('placeholder'));

describe('organizar el menú', () => {
  it('arrastra, oculta y renombra; al guardar envía el menú completo con la versión leída', async () => {
    const bodies: unknown[] = [];
    const calls = mockApi(me, {
      'GET /platform/menu': () => [200, { version: 'v1', items }],
      'PUT /platform/menu': ({ body, key }) => {
        bodies.push({ body, hasKey: key !== null });
        return [200, { version: 'v2', items }];
      },
    });
    renderApp('/admin/menu');
    await screen.findByRole('list', { name: 'Opciones de Ventas' });
    expect(screen.getByRole('button', { name: 'Guardar' })).toBeDisabled();

    expect(drag('returns', 'orders')).toBe(true);
    expect(order('Opciones de Ventas')).toEqual(['Devoluciones', 'Pedidos', 'Cotizaciones']);
    await userEvent.click(screen.getByRole('checkbox', { name: 'Mostrar Cotizaciones' }));
    await userEvent.type(screen.getByRole('textbox', { name: 'Nombre de Pedidos' }), 'Órdenes');
    const menuReads = calls.filter((c) => c === 'GET /me/menu').length;
    await userEvent.click(screen.getByRole('button', { name: 'Guardar' }));

    await waitFor(() => expect(toastStore.get()).toContainEqual(expect.objectContaining({ variant: 'success', title: 'Menú guardado.' })));
    expect(bodies).toEqual([
      {
        hasKey: true,
        body: {
          version: 'v1',
          items: [
            { code: 'sales', hidden: false, label: null },
            { code: 'returns', hidden: false, label: null },
            { code: 'orders', hidden: false, label: 'Órdenes' },
            { code: 'quotes', hidden: true, label: null },
            { code: 'admin', hidden: false, label: null },
            { code: 'menu', hidden: false, label: null },
          ],
        },
      },
    ]);
    // Quien lo organiza ve el resultado en su propia barra lateral.
    await waitFor(() => expect(calls.filter((c) => c === 'GET /me/menu').length).toBeGreaterThan(menuReads));
  });

  it('no se puede soltar en otro grupo, pero un grupo entero sí se mueve aunque se suelte sobre sus opciones', async () => {
    mockApi(me, { 'GET /platform/menu': () => [200, { version: 'v1', items }] });
    renderApp('/admin/menu');
    await screen.findByRole('list', { name: 'Opciones de Ventas' });

    expect(drag('orders', 'menu')).toBe(false);
    expect(order('Opciones de Ventas')).toEqual(['Pedidos', 'Cotizaciones', 'Devoluciones']);

    expect(drag('admin', 'quotes')).toBe(true);
    expect(order('Menú')[0]).toBe('Administración');
  });

  it('con el teclado: los botones mueven, anuncian la posición y no hacen nada en el extremo', async () => {
    mockApi(me, { 'GET /platform/menu': () => [200, { version: 'v1', items }] });
    renderApp('/admin/menu');
    await screen.findByRole('list', { name: 'Opciones de Ventas' });

    const up = screen.getByRole('button', { name: 'Subir Pedidos' });
    expect(up).toHaveAttribute('aria-disabled', 'true');
    await userEvent.click(up);
    expect(screen.getByRole('button', { name: 'Guardar' })).toBeDisabled();

    screen.getByRole('button', { name: 'Bajar Pedidos' }).focus();
    await userEvent.keyboard('{Enter}');
    expect(order('Opciones de Ventas')).toEqual(['Cotizaciones', 'Pedidos', 'Devoluciones']);
    expect(screen.getByText('Pedidos quedó en la posición 2 de 3.')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Bajar Pedidos' })).toHaveFocus();
  });

  it('lo imprescindible para administrar el menú no se puede ocultar', async () => {
    mockApi(me, { 'GET /platform/menu': () => [200, { version: 'v1', items }] });
    renderApp('/admin/menu');
    expect(await screen.findByRole('checkbox', { name: 'Mostrar Menú (siempre visible)' })).toBeDisabled();
  });

  it('si otra persona lo cambió, no lo pisa: avisa y al recargar muestra lo suyo', async () => {
    let version = 'v1';
    mockApi(me, {
      'GET /platform/menu': () => [200, { version, items: version === 'v1' ? items : items.filter((i) => i.code !== 'quotes') }],
      'PUT /platform/menu': () => {
        version = 'v2';
        return problem(409, 'concurrency.conflict');
      },
    });
    renderApp('/admin/menu');
    await userEvent.click(await screen.findByRole('checkbox', { name: 'Mostrar Pedidos' }));
    await userEvent.click(screen.getByRole('button', { name: 'Guardar' }));

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('Otro usuario modificó este registro');
    await userEvent.click(within(alert).getByRole('button', { name: 'Reintentar' }));
    await waitFor(() => expect(order('Opciones de Ventas')).toEqual(['Pedidos', 'Devoluciones']));
    expect(screen.getByRole('checkbox', { name: 'Mostrar Pedidos' })).toBeChecked();
  });

  it('sin el permiso, la pantalla no abre ni se pide el menú de la organización', async () => {
    const calls = mockApi({ ...me, permissions: [] }, {});
    renderApp('/admin/menu');
    expect(await screen.findByRole('alert')).toHaveTextContent('No tienes acceso a esta pantalla');
    expect(calls).not.toContain('GET /platform/menu');
  });
});

describe('borrador del menú', () => {
  it('mover a un vecino lo intercambia en los dos sentidos', () => {
    const codes = (draft: readonly MenuSetting[]) => draft.filter((i) => i.parentCode === 'sales').map((i) => i.code);
    expect(codes(moveTo(items, 'orders', 'quotes'))).toEqual(['quotes', 'orders', 'returns']);
    expect(codes(moveTo(items, 'returns', 'quotes'))).toEqual(['orders', 'returns', 'quotes']);
    expect(moveTo(items, 'orders', 'menu')).toBe(items);
  });

  it('restaurar deshace orden, nombres y ocultos', () => {
    const changed = moveTo(items, 'orders', 'returns').map((i) => (i.code === 'quotes' ? { ...i, hidden: true, label: 'Ofertas' } : i));
    expect(toRequest(toDefaults(changed))).toEqual(toRequest(items));
  });
});
