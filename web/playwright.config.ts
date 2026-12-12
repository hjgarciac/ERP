import { existsSync, readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { defineConfig, devices } from '@playwright/test';

/**
 * e2e contra el entorno local (deploy/local): Keycloak en :8080 debe estar arriba (scripts/dev.ps1 up).
 * Credenciales: E2E_USERNAME / E2E_PASSWORD, o el usuario "dev" del realm con la contraseña de
 * deploy/local/.env (o .env.example): son valores locales de desarrollo, no secretos.
 */
function readLocalEnv(name: string): string | undefined {
  for (const file of ['../deploy/local/.env', '../deploy/local/.env.example']) {
    const path = resolve(import.meta.dirname, file);
    if (!existsSync(path)) continue;
    const line = readFileSync(path, 'utf8')
      .split(/\r?\n/)
      .find((l) => l.startsWith(`${name}=`));
    if (line) return line.slice(name.length + 1).trim();
  }
  return undefined;
}

process.env['E2E_USERNAME'] ??= 'dev';
process.env['E2E_PASSWORD'] ??= readLocalEnv('KEYCLOAK_DEV_USER_PASSWORD') ?? '';

const baseURL = process.env['E2E_BASE_URL'] ?? 'http://localhost:5173';

export default defineConfig({
  testDir: './e2e',
  fullyParallel: false,
  // Comparten el tenant de desarrollo (p. ej. su política de 2FA): una a la vez.
  workers: 1,
  forbidOnly: Boolean(process.env['CI']),
  retries: process.env['CI'] ? 1 : 0,
  reporter: [['list'], ['html', { open: 'never' }]],
  use: {
    baseURL,
    locale: 'es-CO',
    timezoneId: 'UTC',
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
  },
  projects: [{ name: 'chromium', use: { ...devices['Desktop Chrome'] } }],
  webServer: {
    command: 'npm run dev',
    url: baseURL,
    reuseExistingServer: !process.env['CI'],
    timeout: 60_000,
  },
});
