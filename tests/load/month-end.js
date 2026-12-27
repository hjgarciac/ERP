// Fin de mes: todo a la vez. 1.000 tenants con datos, 500 trabajando. Ver README.md.
import exec from 'k6/execution';
import { sleep } from 'k6';
import { Counter, Trend } from 'k6/metrics';
import { ACTIVE, WARMUP, activeTenant, get, largeTenant, pick, post, tenantAt } from './lib/api.js';

const LINES = 20;
const RATE = Number(__ENV.INVOICE_RATE || 1);
const PEAK = Number(__ENV.INVOICE_PEAK || 2 * RATE);
const STOCK = Number(__ENV.STOCK_RATE || 10);
const REPORTS = Number(__ENV.REPORT_RATE || 6);
const IMPORTS = Number(__ENV.IMPORTS || 3);
const IMPORT_ROWS = Number(__ENV.IMPORT_ROWS || 500);
const [STEADY, SPIKE] = [__ENV.STEADY || '60s', __ENV.SPIKE || '30s'];
const seconds = (text) => Number(text.replace('s', ''));
const TOTAL = `${seconds(WARMUP) + seconds(STEADY) + seconds(SPIKE)}s`;
// De cada cien facturas, cuántas son del tenant con dos millones de líneas: emitir no debe depender del histórico.
const LARGE_SHARE = Number(__ENV.LARGE_SHARE || 2) / 100;
const ONLY = (__ENV.ONLY || 'invoices,stock,reports,imports').split(',');

const importTime = new Trend('import_duration', true);
const importedRows = new Counter('imported_rows');
const importFailures = new Counter('import_failures');

const scenarios = {
  // Facturas de 20 líneas emitidas de una vez: carga normal y, al final, el pico.
  invoices: {
    executor: 'ramping-arrival-rate', exec: 'invoice', startRate: 1, timeUnit: '1s', preAllocatedVUs: 100, maxVUs: 400,
    stages: [
      { duration: WARMUP, target: RATE }, { duration: STEADY, target: RATE }, { duration: '0s', target: PEAK }, { duration: SPIKE, target: PEAK },
    ],
  },
  // Lo que consulta quien vende: disponibilidad de un producto, búsqueda con precio y existencias, y la lista de saldos.
  stock: { executor: 'constant-arrival-rate', exec: 'stock', rate: STOCK, timeUnit: '1s', duration: TOTAL, preAllocatedVUs: 200, maxVUs: 300 },
  // La mitad en tenants normales y la otra en el de dos millones de líneas.
  reports: { executor: 'constant-arrival-rate', exec: 'report', rate: REPORTS, timeUnit: '1m', duration: TOTAL, preAllocatedVUs: 20, maxVUs: 60 },
  // Varios tenants suben a la vez un archivo de productos, después del calentamiento.
  imports: { executor: 'per-vu-iterations', exec: 'importProducts', vus: IMPORTS, iterations: 1, startTime: WARMUP, maxDuration: '5m' },
};

export const options = {
  scenarios: Object.fromEntries(Object.entries(scenarios).filter(([name]) => ONLY.includes(name))),
  // Los objetivos de servicio.
  thresholds: {
    'http_req_duration{name:invoice.issue}': ['p(95)<500'],
    'http_req_duration{name:stock.availability}': ['p(95)<100'],
    'http_req_duration{name:stock.list}': ['p(95)<100'],
    'http_req_duration{name:stock.lookup}': ['p(95)<100'],
    'http_req_duration{name:report.dashboard}': ['p(95)<3000'],
    'http_req_duration{name:report.sales}': ['p(95)<3000'],
    'http_req_duration{name:report.stock}': ['p(95)<3000'],
    'http_req_duration{name:report.aging}': ['p(95)<3000'],
    http_req_failed: ['rate<0.01'],
    dropped_iterations: ['count<1'],
    import_failures: ['count<1'],
    import_duration: ['p(95)<120000'],
  },
};

export function invoice() {
  const tenant = Math.random() < LARGE_SHARE ? largeTenant() : activeTenant();
  const branch = Math.random() < 0.6 ? 0 : 1;
  const first = Math.floor(Math.random() * (tenant.products.length - LINES));
  post(tenant, 'invoice.issue', '/api/v1/sales/invoices', {
    branchId: tenant.branches[branch],
    partyId: pick(tenant.customers),
    warehouseId: tenant.warehouses[branch * 2],
    payment: Math.random() < 0.6 ? { kind: 'cash' } : { kind: 'credit', creditDays: 30 },
    lines: tenant.products.slice(first, first + LINES).map((productId, i) => ({
      productId, quantity: String(1 + (i % 5)), discountPercent: i % 10 === 0 ? '5' : '0',
    })),
    issue: true,
  });
}

export function stock() {
  const tenant = activeTenant();
  const kind = Math.random();
  if (kind < 0.6) {
    get(tenant, 'stock.availability', `/api/v1/inventory/availability?productId=${pick(tenant.products)}`);
  } else if (kind < 0.9) {
    const text = String(1 + Math.floor(Math.random() * 60)).padStart(6, '0');
    get(tenant, 'stock.lookup', `/api/v1/sales/products/lookup?branchId=${tenant.branches[0]}&warehouseId=${tenant.warehouses[0]}&q=SIN-${text}`);
  } else {
    get(tenant, 'stock.list', `/api/v1/inventory/stock?warehouseId=${pick(tenant.warehouses)}`);
  }
}

const day = (daysAgo) => new Date(Date.now() - 5 * 3600e3 - daysAgo * 86400e3).toISOString().slice(0, 10);

export function report() {
  const tenant = Math.random() < 0.5 ? largeTenant() : activeTenant();
  const company = `companyId=${tenant.company}`;
  const period = `${company}&from=${day(pick([29, 89, 364]))}&to=${day(0)}`;
  const [name, path] = pick([
    ['report.dashboard', `/dashboard?${company}`],
    ['report.sales', `/sales?${period}&groupBy=${pick(['day', 'month', 'salesperson', 'customer', 'product'])}`],
    ['report.stock', pick([`/stock-valuation?${company}`, `/turnover?${period}`, `/replenishment?${company}&status=below_min`])],
    ['report.aging', `/${pick(['receivables', 'payables'])}-aging?${company}`],
  ]);
  get(tenant, name, `/api/v1/reports${path}`);
}

export function importProducts() {
  // De los activos, desde el último: así no siempre comparten tenant con quien acaba de facturar.
  const tenant = tenantAt(ACTIVE - 1 - exec.vu.idInInstance % ACTIVE);
  const batch = Date.now().toString(36);
  const rows = Array.from({ length: IMPORT_ROWS }, (_, i) => `IMP-${batch}-${i},Producto importado ${batch} ${i},stockable,unit`);
  const started = Date.now();
  const uploaded = post(
    tenant, 'import.upload', `/api/v1/imports/definitions/catalog.products/files?fileName=${batch}.csv`, `sku,name,type,base_unit\n${rows.join('\n')}\n`, 201,
    'text/csv');
  const route = uploaded && `/api/v1/imports/${uploaded.json('job.id')}`;
  const done = route
    && post(tenant, 'import.validate', `${route}/validation`, {}, 202) && waitFor(tenant, route, 'validated')
    && post(tenant, 'import.confirm', `${route}/confirmation`, { skipInvalid: false }, 202) && waitFor(tenant, route, 'completed');
  if (done) {
    importTime.add(Date.now() - started);
    importedRows.add(IMPORT_ROWS);
  } else {
    importFailures.add(1);
  }
}

function waitFor(tenant, route, wanted) {
  for (;;) {
    const job = get(tenant, 'import.status', route).json();
    if (job.status === wanted) {
      return true;
    }
    if (['failed', 'cancelled', 'completed_with_errors'].includes(job.status)) {
      console.error(`Importación ${job.status}: ${job.failure || job.errorCount}`);
      return false;
    }
    sleep(1);
  }
}
