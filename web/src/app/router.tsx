import type { QueryClient } from '@tanstack/react-query';
import { createRootRouteWithContext, createRoute, createRouter, lazyRouteComponent, Outlet, redirect, type RouterHistory } from '@tanstack/react-router';
import type { AuthContextProps } from 'react-oidc-context';
import { NotFoundPage, RouteErrorPage, RoutePendingPage } from './pages';
import { queryClient } from './queryClient';
import { CallbackPage } from '@/features/auth/CallbackPage';
import { LoginPage } from '@/features/auth/LoginPage';
import { permissions as catalogPermissions } from '@/features/catalog/api';
import { toProductTab } from '@/features/catalog/tabs';
import { permissions as inventoryPermissions } from '@/features/inventory/api';
import { permissions as purchasingPermissions } from '@/features/purchasing/api';
import { permissions as fiscalPermissions, toFiscalDocumentsSearch } from '@/features/fiscal/api';
import { permissions as receivablesPermissions } from '@/features/receivables/api';
import { permissions as reportsPermissions } from '@/features/reports/api';
import { permissions as salesPermissions, toSalesListSearch } from '@/features/sales/api';
import { permissions as identityPermissions } from '@/features/identity/api';
import { permissions as platformPermissions } from '@/features/platform/api';
import { permissions as currenciesPermissions } from '@/features/currencies/api';
import { permissions as organizationPermissions } from '@/features/organization/api';
import { permissions as partiesPermissions } from '@/features/parties/api';
import { toPartyTab } from '@/features/parties/tabs';
import { permissions as rulesPermissions } from '@/features/rules/api';
import { requireAccess } from '@/shared/auth/access';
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

function requireSession({ context, location }: { context: RouterContext; location: { href: string } }) {
  if (!context.auth.isAuthenticated) {
    throw redirect({ to: '/login', search: { returnTo: location.href }, replace: true });
  }
}

// ---- Protegidas: todo lo que cuelga de "app" exige sesión ----
const appRoute = createRoute({
  getParentRoute: () => rootRoute,
  id: 'app',
  beforeLoad: requireSession,
  component: AppLayout,
  errorComponent: RouteErrorPage,
  notFoundComponent: NotFoundPage,
});

// Las que muestra el menú llevan la misma exigencia que su ítem: sin permiso, la dirección tampoco abre.
// Cada feature en su propio chunk: se descarga al entrar (o al pasar el cursor por el enlace: defaultPreload).
const homeRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/',
  component: lazyRouteComponent(() => import('@/features/home/HomePage'), 'HomePage'),
});
const productsRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/catalog/products',
  beforeLoad: requireAccess({ permission: catalogPermissions.productsRead }),
  component: lazyRouteComponent(() => import('@/features/catalog/ProductsPage'), 'ProductsPage'),
});
const productRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/catalog/products/$productId',
  validateSearch: (search: Record<string, unknown>) => toProductTab(search['tab']),
  beforeLoad: requireAccess({ permission: catalogPermissions.productsRead }),
  component: lazyRouteComponent(() => import('@/features/catalog/ProductPage'), 'ProductPage'),
});
const priceListsRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/catalog/price-lists',
  validateSearch: (search: Record<string, unknown>): { list?: string } =>
    typeof search['list'] === 'string' ? { list: search['list'] } : {},
  beforeLoad: requireAccess({ permission: catalogPermissions.pricesRead }),
  component: lazyRouteComponent(() => import('@/features/catalog/PriceListsPage'), 'PriceListsPage'),
});
const unitsRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/catalog/units',
  beforeLoad: requireAccess({ permission: catalogPermissions.productsRead }),
  component: lazyRouteComponent(() => import('@/features/catalog/UnitsPage'), 'UnitsPage'),
});
const stockRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/inventory/stock',
  beforeLoad: requireAccess({ permission: inventoryPermissions.stockRead }),
  component: lazyRouteComponent(() => import('@/features/inventory/StockPage'), 'StockPage'),
});
const kardexRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/inventory/kardex',
  beforeLoad: requireAccess({ permission: inventoryPermissions.kardexRead }),
  component: lazyRouteComponent(() => import('@/features/inventory/KardexPage'), 'KardexPage'),
});
const adjustmentsRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/inventory/adjustments',
  beforeLoad: requireAccess({ permission: inventoryPermissions.adjustmentCreate }),
  component: lazyRouteComponent(() => import('@/features/inventory/AdjustmentsPage'), 'AdjustmentsPage'),
});
const countsRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/inventory/counts',
  beforeLoad: requireAccess({ permission: inventoryPermissions.countCapture }),
  component: lazyRouteComponent(() => import('@/features/inventory/CountsPage'), 'CountsPage'),
});
const countRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/inventory/counts/$countId',
  beforeLoad: requireAccess({ permission: inventoryPermissions.countCapture }),
  component: lazyRouteComponent(() => import('@/features/inventory/CountRoute'), 'CountRoute'),
});
const transfersRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/inventory/transfers',
  beforeLoad: requireAccess({ permission: inventoryPermissions.transferReceive }),
  component: lazyRouteComponent(() => import('@/features/inventory/TransfersPage'), 'TransfersPage'),
});
const periodsRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/inventory/periods',
  beforeLoad: requireAccess({ permission: inventoryPermissions.periodClose }),
  component: lazyRouteComponent(() => import('@/features/inventory/PeriodsPage'), 'PeriodsPage'),
});
const stockLevelsRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/inventory/stock-levels',
  beforeLoad: requireAccess({ permission: inventoryPermissions.stockRead }),
  component: lazyRouteComponent(() => import('@/features/inventory/StockLevelsPage'), 'StockLevelsPage'),
});
const salesReportRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/reports/sales',
  beforeLoad: requireAccess({ permission: reportsPermissions.salesRead }),
  component: lazyRouteComponent(() => import('@/features/reports/SalesReportPage'), 'SalesReportPage'),
});
const commissionReportRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/reports/commissions',
  beforeLoad: requireAccess({ permission: reportsPermissions.commissionRead }),
  component: lazyRouteComponent(() => import('@/features/reports/CommissionReportPage'), 'CommissionReportPage'),
});
const receivablesAgingRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/reports/receivables-aging',
  beforeLoad: requireAccess({ permission: reportsPermissions.receivableRead }),
  component: lazyRouteComponent(() => import('@/features/reports/AgingReportPage'), 'ReceivablesAgingPage'),
});
const payablesAgingRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/reports/payables-aging',
  beforeLoad: requireAccess({ permission: reportsPermissions.payableRead }),
  component: lazyRouteComponent(() => import('@/features/reports/AgingReportPage'), 'PayablesAgingPage'),
});
const stockValuationRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/reports/stock-valuation',
  beforeLoad: requireAccess({ permission: reportsPermissions.inventoryRead }),
  component: lazyRouteComponent(() => import('@/features/reports/StockReportPages'), 'StockValuationPage'),
});
const stockMovementsRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/reports/stock-movements',
  beforeLoad: requireAccess({ permission: reportsPermissions.inventoryRead }),
  component: lazyRouteComponent(() => import('@/features/reports/StockReportPages'), 'StockMovementsPage'),
});
const turnoverRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/reports/turnover',
  beforeLoad: requireAccess({ permission: reportsPermissions.inventoryRead }),
  component: lazyRouteComponent(() => import('@/features/reports/StockReportPages'), 'TurnoverPage'),
});
const replenishmentRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/reports/replenishment',
  beforeLoad: requireAccess({ permission: reportsPermissions.inventoryRead }),
  component: lazyRouteComponent(() => import('@/features/reports/StockReportPages'), 'ReplenishmentPage'),
});
const fiscalReportRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/reports/fiscal-documents',
  beforeLoad: requireAccess({ permission: reportsPermissions.fiscalRead }),
  component: lazyRouteComponent(() => import('@/features/reports/FiscalReportPage'), 'FiscalReportPage'),
});
const pendingReceiptsRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/purchasing/pending-receipts',
  beforeLoad: requireAccess({ permission: purchasingPermissions.receiptCreate }),
  component: lazyRouteComponent(() => import('@/features/purchasing/PendingReceiptsPage'), 'PendingReceiptsPage'),
});
const quickReceiptRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/purchasing/quick-receipt',
  validateSearch: (search: Record<string, unknown>): { order?: string } =>
    typeof search['order'] === 'string' ? { order: search['order'] } : {},
  beforeLoad: requireAccess({ permission: purchasingPermissions.receiptCreate }),
  component: lazyRouteComponent(() => import('@/features/purchasing/QuickReceiptPage'), 'QuickReceiptPage'),
});
const purchaseOrdersRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/purchasing/orders',
  beforeLoad: requireAccess({ permission: purchasingPermissions.orderRead }),
  component: lazyRouteComponent(() => import('@/features/purchasing/PurchaseDocumentsPage'), 'OrdersPage'),
});
const newPurchaseOrderRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/purchasing/orders/new',
  beforeLoad: requireAccess({ permission: purchasingPermissions.orderCreate }),
  component: lazyRouteComponent(() => import('@/features/purchasing/PurchaseEntryPage'), 'NewOrderPage'),
});
const editPurchaseOrderRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/purchasing/orders/$id/edit',
  beforeLoad: requireAccess({ permission: purchasingPermissions.orderCreate }),
  component: lazyRouteComponent(() => import('@/features/purchasing/PurchaseEntryPage'), 'EditOrderPage'),
});
const purchaseInvoicesRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/purchasing/invoices',
  beforeLoad: requireAccess({ permission: purchasingPermissions.invoiceRead }),
  component: lazyRouteComponent(() => import('@/features/purchasing/PurchaseDocumentsPage'), 'InvoicesPage'),
});
const directPurchaseRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/purchasing/invoices/new',
  beforeLoad: requireAccess({ permission: purchasingPermissions.invoiceCreate }),
  component: lazyRouteComponent(() => import('@/features/purchasing/PurchaseEntryPage'), 'DirectPurchasePage'),
});
const editPurchaseInvoiceRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/purchasing/invoices/$id/edit',
  beforeLoad: requireAccess({ permission: purchasingPermissions.invoiceCreate }),
  component: lazyRouteComponent(() => import('@/features/purchasing/PurchaseEntryPage'), 'EditInvoicePage'),
});
const invoiceReceiptsRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/purchasing/invoices/from-receipts',
  beforeLoad: requireAccess({ permission: purchasingPermissions.invoiceCreate }),
  component: lazyRouteComponent(() => import('@/features/purchasing/InvoiceFromReceiptsPage'), 'InvoiceFromReceiptsPage'),
});
const purchaseApprovalsRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/purchasing/approvals',
  beforeLoad: requireAccess({ permission: purchasingPermissions.orderApprove }),
  component: lazyRouteComponent(() => import('@/features/purchasing/PurchaseApprovalsPage'), 'PurchaseApprovalsPage'),
});
const withholdingCertificatesRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/purchasing/withholding-certificates',
  beforeLoad: requireAccess({ permission: purchasingPermissions.certificateRead }),
  component: lazyRouteComponent(() => import('@/features/purchasing/WithholdingCertificatesPage'), 'WithholdingCertificatesPage'),
});
const withholdingsRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/receivables/withholdings',
  beforeLoad: requireAccess({ permission: receivablesPermissions.withholdingRead }),
  component: lazyRouteComponent(() => import('@/features/receivables/WithholdingsPage'), 'WithholdingsPage'),
});
const receivableRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/receivables/receivable',
  beforeLoad: requireAccess({ permission: receivablesPermissions.receivableRead }),
  component: lazyRouteComponent(() => import('@/features/receivables/OpenItemsPage'), 'ReceivablePage'),
});
const payableRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/receivables/payable',
  beforeLoad: requireAccess({ permission: receivablesPermissions.payableRead }),
  component: lazyRouteComponent(() => import('@/features/receivables/OpenItemsPage'), 'PayablePage'),
});
const receiptsRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/receivables/receipts',
  beforeLoad: requireAccess({ permission: receivablesPermissions.receiptRead }),
  component: lazyRouteComponent(() => import('@/features/receivables/PaymentsPage'), 'ReceiptsPage'),
});
const newReceiptRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/receivables/receipts/new',
  beforeLoad: requireAccess({ permission: receivablesPermissions.receiptCreate }),
  // La partida que se va a cobrar: el recibo se abre con ella.
  validateSearch: (search: Record<string, unknown>): { item?: string } =>
    typeof search['item'] === 'string' && search['item'] ? { item: search['item'] } : {},
  component: lazyRouteComponent(() => import('@/features/receivables/PaymentEntryPage'), 'NewReceiptPage'),
});
const disbursementsRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/receivables/disbursements',
  beforeLoad: requireAccess({ permission: receivablesPermissions.disbursementRead }),
  component: lazyRouteComponent(() => import('@/features/receivables/PaymentsPage'), 'DisbursementsPage'),
});
const newDisbursementRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/receivables/disbursements/new',
  beforeLoad: requireAccess({ permission: receivablesPermissions.disbursementCreate }),
  component: lazyRouteComponent(() => import('@/features/receivables/PaymentEntryPage'), 'NewDisbursementPage'),
});
const myCashRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/receivables/cash',
  beforeLoad: requireAccess({ permission: receivablesPermissions.cashSessionOperate }),
  component: lazyRouteComponent(() => import('@/features/receivables/MyCashPage'), 'MyCashPage'),
});
const cashSessionsRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/receivables/cash-sessions',
  beforeLoad: requireAccess({ permission: receivablesPermissions.cashSessionRead }),
  component: lazyRouteComponent(() => import('@/features/receivables/CashSessionsPage'), 'CashSessionsPage'),
});
const cashRegistersRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/receivables/cash-registers',
  beforeLoad: requireAccess({ permission: receivablesPermissions.cashRegisterManage }),
  component: lazyRouteComponent(() => import('@/features/receivables/CashRegistersPage'), 'CashRegistersPage'),
});
const accountingExportRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/receivables/accounting-export',
  beforeLoad: requireAccess({ permission: receivablesPermissions.accountingExport }),
  component: lazyRouteComponent(() => import('@/features/receivables/AccountingExportPage'), 'AccountingExportPage'),
});
const counterSaleRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/sales/pos',
  beforeLoad: requireAccess({ permission: salesPermissions.posTicketCreate }),
  component: lazyRouteComponent(() => import('@/features/sales/QuickInvoicePage'), 'CounterSalePage'),
});

const posTicketsRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/sales/pos-tickets',
  beforeLoad: requireAccess({ permission: salesPermissions.posTicketRead }),
  validateSearch: toSalesListSearch,
  component: lazyRouteComponent(() => import('@/features/sales/SalesDocumentsPage'), 'PosTicketsPage'),
});

const editPosTicketRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/sales/pos-tickets/$id/edit',
  beforeLoad: requireAccess({ permission: salesPermissions.posTicketCreate }),
  component: lazyRouteComponent(() => import('@/features/sales/QuickInvoicePage'), 'EditPosTicketPage'),
});

const quickInvoiceRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/sales/quick-invoice',
  beforeLoad: requireAccess({ permission: salesPermissions.invoiceCreate }),
  component: lazyRouteComponent(() => import('@/features/sales/QuickInvoicePage'), 'QuickInvoicePage'),
});
const invoicesRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/sales/invoices',
  beforeLoad: requireAccess({ permission: salesPermissions.invoiceRead }),
  validateSearch: toSalesListSearch,
  component: lazyRouteComponent(() => import('@/features/sales/SalesDocumentsPage'), 'InvoicesPage'),
});
const creditNotesRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/sales/credit-notes',
  beforeLoad: requireAccess({ permission: salesPermissions.creditNoteRead }),
  validateSearch: toSalesListSearch,
  component: lazyRouteComponent(() => import('@/features/sales/SalesDocumentsPage'), 'CreditNotesPage'),
});
const debitNotesRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/sales/debit-notes',
  beforeLoad: requireAccess({ permission: salesPermissions.debitNoteRead }),
  validateSearch: toSalesListSearch,
  component: lazyRouteComponent(() => import('@/features/sales/SalesDocumentsPage'), 'DebitNotesPage'),
});
const salesReturnsRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/sales/returns',
  beforeLoad: requireAccess({ permission: salesPermissions.returnRead }),
  validateSearch: toSalesListSearch,
  component: lazyRouteComponent(() => import('@/features/sales/SalesDocumentsPage'), 'ReturnsPage'),
});
const ordersRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/sales/orders',
  beforeLoad: requireAccess({ permission: salesPermissions.orderRead }),
  validateSearch: toSalesListSearch,
  component: lazyRouteComponent(() => import('@/features/sales/SalesDocumentsPage'), 'OrdersPage'),
});
const quotesRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/sales/quotes',
  beforeLoad: requireAccess({ permission: salesPermissions.quoteRead }),
  validateSearch: toSalesListSearch,
  component: lazyRouteComponent(() => import('@/features/sales/SalesDocumentsPage'), 'QuotesPage'),
});
const newOrderRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/sales/orders/new',
  beforeLoad: requireAccess({ permission: salesPermissions.orderCreate }),
  component: lazyRouteComponent(() => import('@/features/sales/QuickInvoicePage'), 'NewOrderPage'),
});
const newQuoteRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/sales/quotes/new',
  beforeLoad: requireAccess({ permission: salesPermissions.quoteCreate }),
  component: lazyRouteComponent(() => import('@/features/sales/QuickInvoicePage'), 'NewQuotePage'),
});
const editQuoteRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/sales/quotes/$id/edit',
  beforeLoad: requireAccess({ permission: salesPermissions.quoteCreate }),
  component: lazyRouteComponent(() => import('@/features/sales/QuickInvoicePage'), 'EditQuotePage'),
});
const editOrderRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/sales/orders/$id/edit',
  beforeLoad: requireAccess({ permission: salesPermissions.orderCreate }),
  component: lazyRouteComponent(() => import('@/features/sales/QuickInvoicePage'), 'EditOrderPage'),
});
const editInvoiceRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/sales/invoices/$id/edit',
  beforeLoad: requireAccess({ permission: salesPermissions.invoiceCreate }),
  component: lazyRouteComponent(() => import('@/features/sales/QuickInvoicePage'), 'EditInvoicePage'),
});
const salesApprovalsRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/sales/approvals',
  beforeLoad: requireAccess({ permission: salesPermissions.discountApprove }),
  component: lazyRouteComponent(() => import('@/features/sales/ApprovalsPage'), 'ApprovalsPage'),
});
const commissionsRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/sales/commissions',
  beforeLoad: requireAccess({ permission: salesPermissions.commissionRead }),
  component: lazyRouteComponent(() => import('@/features/sales/CommissionsPage'), 'CommissionsPage'),
});
const dataTransferRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/data-transfer',
  // Sin permiso propio: la pantalla ofrece solo las importaciones y listas que el usuario puede usar.
  component: lazyRouteComponent(() => import('@/features/data-transfer/DataTransferPage'), 'DataTransferPage'),
});
const partiesRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/parties',
  beforeLoad: requireAccess({ permission: partiesPermissions.read }),
  component: lazyRouteComponent(() => import('@/features/parties/PartiesPage'), 'PartiesPage'),
});
const partyRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/parties/$partyId',
  validateSearch: (search: Record<string, unknown>) => toPartyTab(search['tab']),
  beforeLoad: requireAccess({ permission: partiesPermissions.read }),
  component: lazyRouteComponent(() => import('@/features/parties/PartyPage'), 'PartyPage'),
});
const usersRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/admin/users',
  beforeLoad: requireAccess({ permission: identityPermissions.usersRead }),
  component: lazyRouteComponent(() => import('@/features/identity/UsersPage'), 'UsersPage'),
});
const userDetailRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/admin/users/$userId',
  beforeLoad: requireAccess({ permission: identityPermissions.usersRead }),
  component: lazyRouteComponent(() => import('@/features/identity/UserDetailPage'), 'UserDetailPage'),
});
const rolesRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/admin/roles',
  beforeLoad: requireAccess({ permission: identityPermissions.rolesRead }),
  component: lazyRouteComponent(() => import('@/features/identity/RolesPage'), 'RolesPage'),
});
const newRoleRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/admin/roles/new',
  validateSearch: (search: Record<string, unknown>): { from?: string } =>
    typeof search['from'] === 'string' ? { from: search['from'] } : {},
  beforeLoad: requireAccess({ permission: identityPermissions.rolesManage }),
  component: lazyRouteComponent(() => import('@/features/identity/RolePage'), 'NewRolePage'),
});
const roleRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/admin/roles/$roleId',
  beforeLoad: requireAccess({ permission: identityPermissions.rolesRead }),
  component: lazyRouteComponent(() => import('@/features/identity/RolePage'), 'RolePage'),
});
const securityRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/admin/security',
  beforeLoad: requireAccess({ permission: identityPermissions.policyRead }),
  component: lazyRouteComponent(() => import('@/features/identity/SecurityPage'), 'SecurityPage'),
});
const parametersRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/admin/parameters',
  beforeLoad: requireAccess({ permission: platformPermissions.parametersRead }),
  component: lazyRouteComponent(() => import('@/features/platform/ParametersPage'), 'ParametersPage'),
});
const usageRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/admin/usage',
  beforeLoad: requireAccess({ permission: platformPermissions.usageRead, flag: 'platform.tenant_usage' }),
  component: lazyRouteComponent(() => import('@/features/platform/UsagePage'), 'UsagePage'),
});
const menuRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/admin/menu',
  beforeLoad: requireAccess({ permission: platformPermissions.menuManage }),
  component: lazyRouteComponent(() => import('@/features/platform/MenuPage'), 'MenuPage'),
});
const ruleSetsRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/admin/rules',
  beforeLoad: requireAccess({ permission: rulesPermissions.read }),
  component: lazyRouteComponent(() => import('@/features/rules/RuleSetsPage'), 'RuleSetsPage'),
});
const valueUnitsRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/admin/rules/units',
  beforeLoad: requireAccess({ permission: rulesPermissions.read }),
  component: lazyRouteComponent(() => import('@/features/rules/ValueUnitsPage'), 'ValueUnitsPage'),
});
const ruleSetRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/admin/rules/$versionId',
  beforeLoad: requireAccess({ permission: rulesPermissions.read }),
  component: lazyRouteComponent(() => import('@/features/rules/RuleSetPage'), 'RuleSetPage'),
});
const currenciesRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/admin/currencies',
  beforeLoad: requireAccess({ permission: currenciesPermissions.settingsRead }),
  component: lazyRouteComponent(() => import('@/features/currencies/CurrenciesPage'), 'CurrenciesPage'),
});
const exchangeRatesRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/admin/exchange-rates',
  beforeLoad: requireAccess({ permission: currenciesPermissions.ratesRead }),
  component: lazyRouteComponent(() => import('@/features/currencies/ExchangeRatesPage'), 'ExchangeRatesPage'),
});
const companiesRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/admin/companies',
  beforeLoad: requireAccess({ permission: organizationPermissions.structureRead }),
  component: lazyRouteComponent(() => import('@/features/organization/CompaniesPage'), 'CompaniesPage'),
});
const warehousesRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/admin/warehouses',
  beforeLoad: requireAccess({ permission: organizationPermissions.structureRead }),
  component: lazyRouteComponent(() => import('@/features/organization/WarehousesPage'), 'WarehousesPage'),
});
const numberingRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/admin/numbering',
  beforeLoad: requireAccess({ permission: organizationPermissions.numberingRead }),
  component: lazyRouteComponent(() => import('@/features/organization/NumberingPage'), 'NumberingPage'),
});
const fiscalConnectionsRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/admin/fiscal-connections',
  beforeLoad: requireAccess({ permission: fiscalPermissions.connectionRead }),
  component: lazyRouteComponent(() => import('@/features/fiscal/FiscalConnectionsPage'), 'FiscalConnectionsPage'),
});
const fiscalDocumentsRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/fiscal/documents',
  validateSearch: toFiscalDocumentsSearch,
  beforeLoad: requireAccess({ permission: fiscalPermissions.documentRead }),
  component: lazyRouteComponent(() => import('@/features/fiscal/FiscalDocumentsPage'), 'FiscalDocumentsPage'),
});
const fiscalCalendarRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/fiscal/calendar',
  beforeLoad: requireAccess({ permission: fiscalPermissions.calendarRead }),
  component: lazyRouteComponent(() => import('@/features/fiscal/FiscalCalendarPage'), 'FiscalCalendarPage'),
});
const legalReportsRoute = createRoute({
  getParentRoute: () => appRoute,
  path: '/fiscal/reports',
  beforeLoad: requireAccess({ permission: fiscalPermissions.reportExport }),
  component: lazyRouteComponent(() => import('@/features/fiscal/LegalReportsPage'), 'LegalReportsPage'),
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

// ---- Consola de los operadores de la plataforma: sin tenant y con su propia carcasa ----
const platformRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: '/platform',
  beforeLoad: requireSession,
  component: lazyRouteComponent(() => import('@/features/platform/PlatformLayout'), 'PlatformLayout'),
  errorComponent: RouteErrorPage,
  notFoundComponent: NotFoundPage,
});
const tenantsRoute = createRoute({
  getParentRoute: () => platformRoute,
  path: '/',
  component: lazyRouteComponent(() => import('@/features/platform/TenantsPage'), 'TenantsPage'),
});
const tenantRoute = createRoute({
  getParentRoute: () => platformRoute,
  path: '/tenants/$tenantId',
  component: lazyRouteComponent(() => import('@/features/platform/TenantPage'), 'TenantPage'),
});
const plansRoute = createRoute({
  getParentRoute: () => platformRoute,
  path: '/plans',
  component: lazyRouteComponent(() => import('@/features/platform/PlansPage'), 'PlansPage'),
});
const flagsRoute = createRoute({
  getParentRoute: () => platformRoute,
  path: '/flags',
  component: lazyRouteComponent(() => import('@/features/platform/FlagsPage'), 'FlagsPage'),
});

export const routeTree = rootRoute.addChildren([
  loginRoute,
  callbackRoute,
  appRoute.addChildren([
    homeRoute,
    productsRoute,
    productRoute,
    priceListsRoute,
    unitsRoute,
    stockRoute,
    kardexRoute,
    adjustmentsRoute,
    countsRoute,
    countRoute,
    transfersRoute,
    periodsRoute,
    stockLevelsRoute,
    salesReportRoute,
    commissionReportRoute,
    receivablesAgingRoute,
    payablesAgingRoute,
    stockValuationRoute,
    stockMovementsRoute,
    turnoverRoute,
    replenishmentRoute,
    fiscalReportRoute,
    counterSaleRoute,
    posTicketsRoute,
    editPosTicketRoute,
    quickInvoiceRoute,
    pendingReceiptsRoute,
    quickReceiptRoute,
    purchaseOrdersRoute,
    newPurchaseOrderRoute,
    editPurchaseOrderRoute,
    purchaseInvoicesRoute,
    directPurchaseRoute,
    editPurchaseInvoiceRoute,
    invoiceReceiptsRoute,
    purchaseApprovalsRoute,
    withholdingCertificatesRoute,
    withholdingsRoute,
    receivableRoute,
    payableRoute,
    receiptsRoute,
    newReceiptRoute,
    disbursementsRoute,
    newDisbursementRoute,
    accountingExportRoute,
    myCashRoute,
    cashSessionsRoute,
    cashRegistersRoute,
    invoicesRoute,
    ordersRoute,
    quotesRoute,
    newOrderRoute,
    newQuoteRoute,
    editQuoteRoute,
    editOrderRoute,
    editInvoiceRoute,
    creditNotesRoute,
    debitNotesRoute,
    salesReturnsRoute,
    salesApprovalsRoute,
    commissionsRoute,

    partiesRoute,
    partyRoute,
    usersRoute,
    userDetailRoute,
    rolesRoute,
    newRoleRoute,
    roleRoute,
    securityRoute,
    parametersRoute,
    usageRoute,
    menuRoute,
    ruleSetsRoute,
    valueUnitsRoute,
    ruleSetRoute,
    currenciesRoute,
    exchangeRatesRoute,
    companiesRoute,
    warehousesRoute,
    numberingRoute,
    fiscalConnectionsRoute,
    fiscalDocumentsRoute,
    fiscalCalendarRoute,
    legalReportsRoute,
    profileRoute,
    sessionsRoute,
    settingsRoute,
    dataTransferRoute,
  ]),
  platformRoute.addChildren([tenantsRoute, tenantRoute, plansRoute, flagsRoute]),
]);

/** @param history Solo en pruebas; en la aplicación, la del navegador. */
export function createAppRouter(context: RouterContext, history?: RouterHistory) {
  return createRouter({
    routeTree,
    context,
    ...(history ? { history } : {}),
    defaultPreload: 'intent',
    defaultErrorComponent: RouteErrorPage,
    defaultPendingComponent: RoutePendingPage,
    scrollRestoration: true,
  });
}

export const router = createAppRouter({ auth: { isAuthenticated: false }, queryClient });

declare module '@tanstack/react-router' {
  interface Register {
    router: typeof router;
  }
}
