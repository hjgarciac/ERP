import type { QueryClient } from '@tanstack/react-query';
import { createRootRouteWithContext, createRoute, createRouter, lazyRouteComponent, Outlet, redirect } from '@tanstack/react-router';
import type { AuthContextProps } from 'react-oidc-context';
import { NotFoundPage, RouteErrorPage } from './pages';
import { queryClient } from './queryClient';
import { CallbackPage } from '@/features/auth/CallbackPage';
import { LoginPage } from '@/features/auth/LoginPage';
import { safeReturnTo } from '@/shared/auth/userManager';
import { AppLayout } from '@/shared/layout/AppLayout';

export interface RouterContext {
  auth: Pick<AuthContextProps, 'isAuthenticated'>;
  queryClient: QueryClient;
}

const rootRoute = createRootRouteWithContext<RouterContext>()({
  component: Outlet,
  notFoundComponent: NotFoundPage,
});

// ---- Públicas ----
const loginRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: '/login',
  validateSearch: (search: Record<string, unknown>): { returnTo?: string } =>
    typeof search['returnTo'] === 'string' ? { returnTo: search['returnTo'] } : {},
  beforeLoad: ({ context, search }) => {
    if (context.auth.isAuthenticated) throw redirect({ href: safeReturnTo(search.returnTo), replace: true });
  },
  component: LoginPage,
});

const callbackRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: '/auth/callback',
  component: CallbackPage,
});

// ---- Protegidas: todo lo que cuelga de "app" exige sesión ----
const appRoute = createRoute({
  getParentRoute: () => rootRoute,
  id: 'app',
  beforeLoad: ({ context, location }) => {
    if (!context.auth.isAuthenticated) {
      throw redirect({ to: '/login', search: { returnTo: location.href }, replace: true });
    }
  },
  component: AppLayout,
  errorComponent: RouteErrorPage,
  notFoundComponent: NotFoundPage,
});

// Cada feature en su propio chunk: se descarga al entrar (o al pasar el cursor por el enlace: defaultPreload).
const homeRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/',
  component: lazyRouteComponent(() => import('@/features/home/HomePage'), 'HomePage'),
});
const productsRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/catalog/products',
  component: lazyRouteComponent(() => import('@/features/catalog/products/ProductsPage'), 'ProductsPage'),
});
const usersRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/admin/users',
  component: lazyRouteComponent(() => import('@/features/identity/UsersPage'), 'UsersPage'),
});
const userDetailRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/admin/users/$userId',
  component: lazyRouteComponent(() => import('@/features/identity/UserDetailPage'), 'UserDetailPage'),
});
const rolesRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/admin/roles',
  component: lazyRouteComponent(() => import('@/features/identity/RolesPage'), 'RolesPage'),
});
const newRoleRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/admin/roles/new',
  validateSearch: (search: Record<string, unknown>): { from?: string } =>
    typeof search['from'] === 'string' ? { from: search['from'] } : {},
  component: lazyRouteComponent(() => import('@/features/identity/RolePage'), 'NewRolePage'),
});
const roleRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/admin/roles/$roleId',
  component: lazyRouteComponent(() => import('@/features/identity/RolePage'), 'RolePage'),
});
const securityRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/admin/security',
  component: lazyRouteComponent(() => import('@/features/identity/SecurityPage'), 'SecurityPage'),
});
const profileRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/account/profile',
  component: lazyRouteComponent(() => import('@/features/account/ProfilePage'), 'ProfilePage'),
});
const sessionsRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/account/sessions',
  component: lazyRouteComponent(() => import('@/features/account/SessionsPage'), 'SessionsPage'),
});
const settingsRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/settings',
  component: lazyRouteComponent(() => import('@/features/settings/SettingsPage'), 'SettingsPage'),
});

export const routeTree = rootRoute.addChildren([
  loginRoute,
  callbackRoute,
  appRoute.addChildren([
    homeRoute,
    productsRoute,
    usersRoute,
    userDetailRoute,
    rolesRoute,
    newRoleRoute,
    roleRoute,
    securityRoute,
    profileRoute,
    sessionsRoute,
    settingsRoute,
  ]),
]);

export function createAppRouter(context: RouterContext) {
  return createRouter({
    routeTree,
    context,
    defaultPreload: 'intent',
    defaultErrorComponent: RouteErrorPage,
    scrollRestoration: true,
  });
}

export const router = createAppRouter({ auth: { isAuthenticated: false }, queryClient });

declare module '@tanstack/react-router' {
  interface Register {
    router: typeof router;
  }
}
