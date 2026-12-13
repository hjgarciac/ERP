# web — frontend del ERP

React 19 + TypeScript estricto + Vite, TanStack Router/Query, react-i18next, Radix (estilo shadcn) con Tailwind,
OIDC con PKCE contra Keycloak y cliente de Api generado desde OpenAPI. Decisión: [ADR-0007](../docs/adr/0007-react-typescript-vite.md).

## Correr en local

Requisitos: Node 22.12+ (CI usa 24), entorno local arriba (`scripts/dev.ps1 up`: Keycloak en `:8080`) y, para datos
reales, la Api en `:5080`.

```powershell
dotnet run --project src/Host/Erp.Api      # desde la raíz del repo (opcional: la pantalla de Inicio llama a /api/v1/me)
cd web
npm install
npm run dev                                 # http://localhost:5173 (usuario dev / contraseña de deploy/local/.env)
```

Vite hace de proxy de `/api` hacia la Api (mismo origen: sin CORS). El puerto 5173 es fijo porque es el origen
registrado del cliente `erp-web` en Keycloak. Configuración en [.env.example](.env.example) (copiar a `.env.local`).

| Script | Qué hace |
|--------|----------|
| `npm run dev` | Servidor de desarrollo |
| `npm run build` / `preview` | Build de producción en `dist/` y su vista previa |
| `npm run lint` | ESLint (TypeScript con tipos, hooks, accesibilidad jsx-a11y), sin warnings |
| `npm run typecheck` | `tsc` estricto |
| `npm run test` | Vitest + Testing Library (jsdom) |
| `npm run e2e` | Playwright contra el entorno local: login y layout; alta completa de un usuario (invitación, 2FA, bloqueo), que necesita Api, worker y Mailpit; crear, simular y publicar reglas, que necesita la Api y el usuario en español |
| `npm run gen:api` | Exporta el OpenAPI de Erp.Api (`dotnet build`) y regenera `src/shared/api/schema.gen.ts` |
| `npm run gen:api:ts` | Solo regenera el cliente desde el documento versionado (`-- --check` para verificar en CI) |

La primera vez, `npx playwright install chromium`.

## Estructura

```
src/
  app/                 Router (rutas públicas y protegidas), proveedores, QueryClient
  features/<modulo>/   Pantallas por módulo (home, catalog, identity, rules, account, settings, auth). Cada una en su propio chunk.
  shared/
    api/               Cliente openapi-fetch tipado, ProblemDetails → ApiError, QueryClient global, mutaciones idempotentes
    auth/              UserManager OIDC (PKCE, refresco silencioso), sesión, claims, usuario y permisos (useMe, usePermissions), perfil
    i18n/              i18next, idiomas, locales/<idioma>/<namespace>.json, formato Intl, zona horaria
    layout/            Carcasa: menú lateral, cabecera, paleta de comandos, ayuda de atajos, banner offline
    shortcuts/         Catálogo de atajos (fuente única), parser y proveedor de teclado
    ui/                Componentes accesibles (Radix) y DataTable
    theme/ offline/ lib/ config/
```

Un módulo nuevo: `src/features/<modulo>/`, sus rutas en `app/router.tsx` (con `lazyRouteComponent`) y su
namespace de traducción en `shared/i18n/locales/*/<modulo>.json`. El menú no se declara aquí: el módulo lo hace en el
backend con `AddMenuItems` (ADR-0013) y la ruta lleva `beforeLoad: requireAccess({ permission })` con el mismo permiso que el
ítem. Si el icono no está en `shared/layout/MenuIcon.tsx`, se añade.

## Decisiones

**Autenticación.** Authorization Code + PKCE (S256) con `oidc-client-ts`/`react-oidc-context` contra el cliente
público `erp-web`. Sesión en `sessionStorage`. El access token (5 min) se renueva 60 s antes de expirar con el refresh
token; si una llamada recibe 401 se intenta una renovación y se repite una vez; si falla, se descarta la sesión local
y el guard de rutas manda a `/login?returnTo=...` (solo rutas del mismo origen: sin redirecciones abiertas). El
cierre de sesión es RP-initiated logout en Keycloak. El tenant viaja en el token: el cliente nunca lo envía.
Keycloak rota el refresh token, así que las renovaciones simultáneas comparten una sola petición. Al **duplicar una
pestaña** ambas copian el mismo refresh token: la segunda en renovar tendrá que iniciar sesión de nuevo.

**Usuario y permisos.** `useMe()` trae de la Api idioma, zona horaria y permisos; `usePermissions()` decide qué menús y
botones se muestran (quien autoriza es la Api). Si la Api niega todo el acceso (`user.blocked`, `tenant.inactive`...) la
carcasa muestra "Sin acceso".

**Api.** `api.GET('/api/v1/me')` está tipado desde el OpenAPI (versionado en
`src/Host/Erp.Api/openapi/Erp.Api.json`). `unwrap()` devuelve los datos o lanza `ApiError` con el `code` estable del
ProblemDetails; la UI traduce `errors:<code>` y, si no existe, un mensaje genérico por status. Los errores de
consultas se muestran en la pantalla (`ErrorState`, con reintento); los de mutaciones, como notificación.

**Offline.** Sin red, TanStack Query pausa consultas y mutaciones y muestra el banner "Sin conexión". Las escrituras
con `useIdempotentMutation` llevan `Idempotency-Key` (una por envío, la misma en reintentos y al reanudar), así que
se reintentan solas ante errores transitorios y al reconectar sin riesgo de duplicar. Las mutaciones en pausa no
sobreviven a recargar la página.

**i18n y formato.** Todo texto visible es clave de traducción (es-CO por defecto, en-US de ejemplo; cada idioma se
descarga solo cuando se usa). Para añadir un idioma: `locales/<código>/*.json` y una línea en `i18n/languages.ts`.
`useFormat()` formatea con `Intl` según el idioma y la zona horaria del perfil: los decimales llegan como string y
nunca pasan por `float`; las fechas contables (`date`) no se desplazan por zona horaria; los instantes (`timestamptz`)
se muestran en la zona del perfil (*Mi perfil*; vale en cualquier navegador).

**Accesibilidad.** Componentes Radix (foco atrapado en diálogos, roles ARIA, teclado), enlace "Saltar al contenido",
foco visible en todo control, `aria-sort`/`caption` en tablas, regiones en vivo para estado y errores, contraste
WCAG AA en tema claro y oscuro (tokens en `src/index.css`) y `prefers-reduced-motion`. `eslint-plugin-jsx-a11y` en lint.

## Atajos de teclado

Se declaran en [`src/shared/shortcuts/catalog.ts`](src/shared/shortcuts/catalog.ts) (la pantalla de ayuda se genera de
ahí) y se enlazan con `useShortcut(id, handler)`. `mod` = Ctrl (Windows/Linux) o ⌘ (macOS).

| Atajo | Acción |
|-------|--------|
| `Ctrl/⌘ + K` | Paleta de comandos (también desde un campo de texto) |
| `?` | Ayuda de atajos |
| `Ctrl/⌘ + B` | Mostrar u ocultar el menú lateral |
| `G` luego `H` / `P` / `S` | Ir a Inicio / Productos / Preferencias |
| `/` | Buscar en la tabla |
| `]` / `[` | Página siguiente / anterior de la tabla |
| `Esc` | Cerrar diálogos y menús |

Los atajos de una tecla no se disparan mientras se escribe en un campo.

## Tabla de datos

`DataTable` recibe columnas y una función `fetchPage({ cursor, limit, sort, filters }, signal)` que devuelve
`{ items, nextCursor }` (keyset: nunca OFFSET). Ofrece orden por columna, búsqueda general y filtros por columna
(texto o lista), tamaño de página, navegación anterior/siguiente con pila de cursores y exportación CSV de todas las
páginas (hasta 10 000 filas; BOM UTF-8, `;` como separador cuando el decimal es `,`, celdas con fórmulas
neutralizadas). La pantalla de Productos la usa con **datos de demostración** hasta que exista
`GET /api/v1/catalog/products`.

## Pantallas

Capturas en [docs/screenshots](docs/screenshots): login, Keycloak, inicio, productos (orden y filtros), paleta de
comandos, atajos, selector de empresa/sucursal, modo oscuro en inglés, sin conexión, error ProblemDetails y móvil.
