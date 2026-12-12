import { createHmac, randomUUID } from 'node:crypto';
import { expect, test, type APIRequestContext, type Page } from '@playwright/test';

/**
 * Recorrido completo del alta de un usuario. Necesita el entorno local arriba (Keycloak y Mailpit), más Erp.Api y
 * Erp.Worker; sin ellos se omite. Deja creado un usuario bloqueado por ejecución.
 */
const mailpit = process.env['E2E_MAILPIT_URL'] ?? 'http://localhost:8025';
const adminUser = process.env['E2E_USERNAME'] ?? 'dev';
const adminPassword = process.env['E2E_PASSWORD'] ?? '';

/** TOTP (RFC 6238) con el secreto tal como lo entrega el formulario de Keycloak. */
function totp(secret: string, step = 0): string {
  const counter = Buffer.alloc(8);
  counter.writeBigUInt64BE(BigInt(Math.floor(Date.now() / 30_000) + step));
  const hash = createHmac('sha1', Buffer.from(secret)).update(counter).digest();
  const offset = hash[19]! & 15;
  return String((hash.readUInt32BE(offset) & 0x7fffffff) % 1_000_000).padStart(6, '0');
}

async function submitCredentials(page: Page, username: string, password: string) {
  await page.goto('/');
  await page.getByRole('button', { name: 'Iniciar sesión' }).click();
  await page.locator('#username').fill(username);
  await page.locator('#password').fill(password);
  await page.locator('#kc-login').click();
}

async function invitationLink(request: APIRequestContext, email: string): Promise<string> {
  let link: string | undefined;
  await expect(async () => {
    const search = await request.get(`${mailpit}/api/v1/search?query=${encodeURIComponent(`to:${email}`)}`);
    const { messages } = (await search.json()) as { messages: { ID: string }[] };
    expect(messages).toHaveLength(1);
    const message = await request.get(`${mailpit}/api/v1/message/${messages[0]!.ID}`);
    link = /http\S+/.exec(((await message.json()) as { Text: string }).Text)?.[0];
    expect(link).toBeTruthy();
  }).toPass({ timeout: 30_000 });
  return link!;
}

async function setMfaRequired(page: Page, required: boolean) {
  await page.getByRole('link', { name: 'Seguridad', exact: true }).click();
  const toggle = page.getByRole('checkbox', { name: 'Exigir verificación en dos pasos' });
  await expect(toggle).toBeEnabled();
  if ((await toggle.isChecked()) !== required) {
    // No check()/uncheck(): la casilla se deshabilita mientras se guarda.
    await toggle.click();
    await expect(page.getByText('Política de seguridad guardada.').first()).toBeVisible();
  }
  await expect(toggle).toBeChecked({ checked: required });
}

test('invitar, configurar la verificación en dos pasos, entrar y perder el acceso al ser bloqueado', async ({ page, browser, request }, testInfo) => {
  test.skip(!adminPassword, 'Sin E2E_PASSWORD ni deploy/local/.env(.example).');
  const services = await Promise.all([
    request.get('/api/v1/me').then((r) => r.status() === 401, () => false),
    request.get(`${mailpit}/api/v1/info`).then((r) => r.ok(), () => false),
  ]);
  test.skip(services.includes(false), 'Sin Erp.Api o Mailpit en el entorno local.');
  test.setTimeout(180_000);

  const email = `e2e-${randomUUID()}@example.com`;
  const password = `Clave-${randomUUID()}`;
  const shot = async (name: string, p: Page) => testInfo.attach(name, { body: await p.screenshot({ fullPage: true }), contentType: 'image/png' });

  await submitCredentials(page, adminUser, adminPassword);
  const invited = await browser.newContext({ locale: 'es-CO', baseURL: new URL(page.url()).origin });
  try {
    // 1) El administrador exige 2FA e invita.
    await setMfaRequired(page, true);
    await shot('seguridad', page);
    await page.getByRole('link', { name: 'Usuarios', exact: true }).click();
    await page.getByRole('button', { name: 'Invitar usuario' }).click();
    const dialog = page.getByRole('dialog', { name: 'Invitar usuario' });
    await dialog.getByLabel('Correo').fill(email);
    await dialog.getByLabel('Nombres').fill('Eva');
    await dialog.getByLabel('Apellidos').fill('Prueba');
    await shot('invitar', page);
    await dialog.getByRole('button', { name: 'Enviar invitación' }).click();
    await expect(page.getByRole('heading', { level: 1, name: 'Eva Prueba' })).toBeVisible();

    // 2) Recibe el correo, crea su contraseña y configura 2FA.
    const guest = await invited.newPage();
    await guest.goto(await invitationLink(request, email));
    await guest.locator('#kc-info-message a, a[href*="action-token"]').first().click();
    let secret = '';
    for (let step = 0; step < 2; step++) {
      await expect(guest.locator('#password-new, #totp')).toBeVisible();
      if (await guest.locator('#password-new').isVisible()) {
        await guest.locator('#password-new').fill(password);
        await guest.locator('#password-confirm').fill(password);
      } else {
        secret = await guest.locator('input[name="totpSecret"]').inputValue();
        await guest.locator('#totp').fill(totp(secret));
        await guest.locator('#userLabel').fill('e2e');
      }
      await guest.locator('[type="submit"]').first().click();
    }
    expect(secret, 'Keycloak no pidió configurar 2FA').not.toBe('');
    await expect(guest.locator('#totp')).toBeHidden();

    // 3) Entra con contraseña y código.
    const app = await invited.newPage();
    await invited.clearCookies();
    await submitCredentials(app, email, password);
    await app.locator('#otp').fill(totp(secret, 1));
    await app.locator('#kc-login').click();
    await expect(app.getByRole('button', { name: /Menú de usuario de Eva Prueba/ })).toBeVisible();
    await expect(app.getByRole('link', { name: 'Usuarios', exact: true })).toHaveCount(0);
    await app.getByRole('link', { name: 'Mis sesiones' }).click();
    await expect(app.getByText('Esta sesión')).toBeVisible();
    await shot('mis-sesiones', app);

    // 4) Cambia su idioma; se aplica y sobrevive a recargar.
    await app.getByRole('link', { name: 'Mi perfil' }).click();
    await app.getByRole('combobox', { name: 'Idioma' }).selectOption('en-US');
    await app.getByRole('button', { name: 'Guardar' }).click();
    await expect(app.getByRole('heading', { level: 1, name: 'My profile' })).toBeVisible();
    await app.reload();
    await expect(app.getByRole('heading', { level: 1, name: 'My profile' })).toBeVisible();
    await shot('mi-perfil', app);

    // 5) El administrador ve su sesión y lo bloquea.
    await page.reload();
    await expect(page.getByText('Activo', { exact: true })).toBeVisible();
    await expect(page.getByRole('button', { name: /^Cerrar la sesión de/ })).toHaveCount(1);
    await shot('detalle', page);
    await page.getByRole('button', { name: 'Bloquear' }).click();
    await page.getByRole('dialog').getByRole('button', { name: 'Bloquear' }).click();
    await expect(page.getByRole('button', { name: 'Activar' })).toBeVisible();

    // 6) Pierde el acceso con el token aún vigente, y Keycloak no lo deja volver a entrar.
    await expect(async () => {
      await app.reload();
      await expect(app.getByRole('heading', { name: 'No access' }).or(app.getByRole('button', { name: 'Sign in' }))).toBeVisible({ timeout: 2_000 });
    }).toPass({ timeout: 30_000 });
    await shot('bloqueado', app);
    await expect(async () => {
      const again = await browser.newContext({ locale: 'es-CO', baseURL: new URL(page.url()).origin });
      const login = await again.newPage();
      await submitCredentials(login, email, password);
      await expect(login.locator('#otp')).toHaveCount(0);
      await expect(login.locator('#username, #kc-error-message').first()).toBeVisible();
      await again.close();
    }).toPass({ timeout: 30_000 });
  } finally {
    await invited.close();
    // El usuario del entorno local debe poder seguir entrando sin 2FA.
    await setMfaRequired(page, false);
  }

  await page.getByRole('link', { name: 'Usuarios', exact: true }).click();
  await page.getByRole('searchbox').fill(email);
  await expect(page.getByRole('row', { name: new RegExp(email) })).toContainText('Bloqueado');
  await shot('usuarios', page);
});
