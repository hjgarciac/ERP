import exec from 'k6/execution';
import http from 'k6/http';
import { check } from 'k6';
import { SharedArray } from 'k6/data';

const BASE = __ENV.BASE_URL || 'http://localhost:15080';
const WORK = __ENV.WORK_DIR || '/work';

// Los crea load.mjs: los ids del Seeder con un token por tenant.
const tenants = new SharedArray('tenants', () => JSON.parse(open(`${WORK}/tenants.json`)));
const large = new SharedArray('large', () => JSON.parse(open(`${WORK}/large.json`)));

/** Los tenants que trabajan durante la prueba; los demás existen, con sus datos, pero nadie entra. */
export const ACTIVE = Math.min(Number(__ENV.ACTIVE_TENANTS || 500), tenants.length);

export const pick = (list) => list[Math.floor(Math.random() * list.length)];

export const activeTenant = () => tenants[Math.floor(Math.random() * ACTIVE)];

export const tenantAt = (index) => tenants[index % tenants.length];

/** El de dos millones de líneas, para los reportes. */
export const largeTenant = () => large[0];

/** Mientras se calienta, .NET compila y los cachés están vacíos: se mide aparte y no cuenta para los objetivos. */
export const WARMUP = __ENV.WARMUP || '120s';
const warmupMs = Number(WARMUP.replace('s', '')) * 1000;

function options(tenant, name, extra) {
  return {
    headers: { Authorization: `Bearer ${tenant.token}`, 'Content-Type': 'application/json', ...(extra || {}) },
    // Sin esto k6 crearía una serie por cada id de la dirección.
    tags: { name: exec.instance.currentTestRunDuration < warmupMs ? 'warmup' : name },
  };
}

function verify(response, name, status) {
  const ok = check(response, { [`${name}: ${status}`]: (r) => r.status === status });
  if (!ok && __ENV.DEBUG) {
    console.error(`${name}: ${response.status} ${String(response.body).slice(0, 400)}`);
  }
  return ok;
}

export function get(tenant, name, path) {
  const response = http.get(`${BASE}${path}`, options(tenant, name));
  verify(response, name, 200);
  return response;
}

export function post(tenant, name, path, body, status = 201, contentType = 'application/json') {
  const response = http.post(
    `${BASE}${path}`,
    typeof body === 'string' ? body : JSON.stringify(body),
    options(tenant, name, { 'Idempotency-Key': crypto.randomUUID(), 'Content-Type': contentType }),
  );
  return verify(response, name, status) ? response : null;
}
