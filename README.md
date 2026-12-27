# ERP SaaS multi-país

ERP en la nube, multi-tenant y multi-país, para pymes. Arranca en **Colombia** y continúa en **Venezuela**.

## Visión

- **Un núcleo, muchos países.** Lo específico de un país, empresa o sector se *configura* (paquetes de
  localización y motor de reglas versionado), no se programa en el núcleo.
- **Módulos:** plataforma, terceros, catálogo, inventario, ventas, compras, cartera, monedas,
  impuestos (motor de reglas), reportes, integraciones y localización.
- **Confiable por diseño:** aislamiento estricto entre tenants (filtro de aplicación + RLS), dinero con
  tipos exactos, documentos emitidos inmutables, integraciones externas asíncronas vía outbox.

## Stack

.NET 10 · ASP.NET Core Minimal APIs · EF Core + Dapper · PostgreSQL 17 · Wolverine + RabbitMQ ·
Redis · Keycloak · React 19 + TypeScript + Vite · OpenTelemetry.
Las decisiones y su justificación están en [docs/adr](docs/adr/README.md).

## Estructura

| Carpeta | Propósito |
|---------|-----------|
| `src/Host` | Procesos ejecutables: `Erp.Api` (HTTP) y `Erp.Worker` (colas y trabajos) |
| `src/BuildingBlocks` | Kernel compartido: tenancy, outbox, auditoría, errores, paginación, reglas |
| `src/Modules` | Módulos de negocio, cada uno con su proyecto `.Contracts` |
| `src/Localization` | Paquetes de país (`Erp.Localization.<ISO>`) y [plantilla para agregar uno](src/Localization/_Template/README.md) |
| `web` | Frontend React |
| `tests` | Pruebas unitarias, de integración, de arquitectura y de carga |
| `docs/adr` | Registro de decisiones de arquitectura |
| `deploy` | Docker Compose local, IaC, Helm |
| `tools` | Herramientas (p. ej. `Erp.Migrator`) |

Las reglas de arquitectura y de modelado están en [CLAUDE.md](CLAUDE.md).

## Requisitos

- .NET SDK 10.0.x
- Node.js 22+ y npm 10+
- Docker con Docker Compose v2.20+ (usa `up --wait`)

## Cómo arrancar

> ⚠️ Frontend: **pendiente**. Infraestructura local, migraciones, API y worker ya arrancan.

### 1. Infraestructura local (Docker)

PostgreSQL 17, Redis, RabbitMQ, Keycloak, Mailpit y observabilidad (Grafana + Prometheus + Loki + Tempo).
Los scripts crean `deploy/local/.env` desde `.env.example` si no existe y esperan a que todo esté *healthy*.

```powershell
./scripts/dev.ps1 up        # Windows (PowerShell)
```

```bash
./scripts/dev.sh up         # Linux / macOS / Git Bash
```

| Comando | Qué hace |
|---------|----------|
| `up` | Levanta los servicios y espera sus healthchecks |
| `status` | Estado y salud de cada servicio |
| `logs [servicio]` | Sigue los logs (p. ej. `logs keycloak`) |
| `down` | Detiene y elimina contenedores; **conserva** los datos |
| `reset` | **Borra** los volúmenes y levanta desde cero (pide confirmación; `-Force` / `--yes` la omite) |

Detalle de servicios, puertos, roles de BD y realm de Keycloak: [deploy/local/README.md](deploy/local/README.md).

### 2. Migraciones

Se aplican con el rol `erp_migrator` (dueño de los esquemas), nunca al arrancar la app.

```bash
dotnet run --project tools/Erp.Migrator -- up      # o: -- status
```

En Development crea además el tenant de desarrollo con el usuario `dev` como administrador.

Si hay tenants creados antes de que existieran las fichas de usuario, su administrador recibe 403. Una sola vez, con
`Identity:KeycloakAdmin` configurado:

```bash
dotnet run --project tools/Erp.Migrator -- link-administrators
```

Registra la única cuenta habilitada de cada tenant sin usuarios. Si hay varias no elige: lo indica y termina con error.

### 3. Backend

```bash
dotnet build Erp.sln
dotnet test --solution Erp.sln            # xUnit v3 sobre MTP (ver global.json); integración requiere Docker
dotnet run --project src/Host/Erp.Api     # http://localhost:5080
dotnet run --project src/Host/Erp.Worker  # en otra terminal
```

Guía para levantar, monitorear y detener todo el entorno: [docs/servicios-locales.md](docs/servicios-locales.md).

- `GET http://localhost:5080/health/live`: el proceso responde.
- `GET http://localhost:5080/health/ready`: PostgreSQL (plataforma y negocio), Redis, RabbitMQ y Keycloak; 503 si alguno falla.
  También falla si la app se conecta con un rol que ignora RLS (superusuario o `BYPASSRLS`).
- El worker no expone HTTP (`Erp.Api` es el único proceso HTTP): ejecuta los mismos checks cada 30 s y
  registra en el log cada cambio de estado.
- Trazas, métricas y logs se exportan por OTLP a `localhost:4317`; se consultan en Grafana
  (http://localhost:3000 → *Explore*: Tempo, Prometheus, Loki). Tableros y alertas: [docs/observabilidad.md](docs/observabilidad.md).

**Autenticación.** La Api valida JWT de Keycloak (realm `erp`): emisor = `Authentication:Authority`, audiencia
`erp-api`, solo RS256, vigencia con 30 s de tolerancia. **Todo endpoint exige por defecto** un usuario con claims
`sub` y `tenant_id` UUID; las sondas `/health/*` son anónimas. El tenant y el usuario de cada petición salen
solo del token (`ITenantContext`, `ICurrentUser`), nunca del body, la ruta ni un header. Sin token o con token
inválido: 401 (`auth.unauthenticated`); token válido sin tenant: 403 (`auth.forbidden`), ambos como ProblemDetails.
`GET /api/v1/me` devuelve el usuario y tenant resueltos. Para probar a mano, un token del usuario `dev` se obtiene
con el flujo Authorization Code + PKCE del cliente `erp-web` (ver [deploy/local/README.md](deploy/local/README.md)).
`/health/ready` incluye la metadata OIDC de Keycloak; si Keycloak cae, los tokens siguen validándose con las claves
en caché.

**Autorización.** Además, todo endpoint de `/api` exige un permiso `modulo.recurso.accion` que su módulo
declara con `services.AddPermissions(...)` (con clave de traducción y funcionalidad de plan) y que el endpoint pide con
`.RequirePermission("catalog.products.read")`, o con alcance:
`.RequirePermission("inventory.stock.read", DataScopeKind.Warehouse, "warehouseId")`. Se evalúa en orden: derecho
del plan del tenant (403 `auth.plan_feature_disabled`), permiso concedido al usuario **en el tenant del token**
(403 `auth.permission_denied`) y alcance de datos (403 `auth.scope_denied`). Un permiso concedido solo sobre una
empresa, sucursal o almacén no abre endpoints sin alcance. **La Api no arranca** si un endpoint de `/api` no exige
permiso ni declara `.AllowWithoutPermission("motivo")`, si exige un permiso no declarado o si su alcance apunta a
un parámetro de ruta inexistente. **Provisional hasta que existan planes (P09)**, todos los tenants tienen
solo la funcionalidad `identity`; el resto se niega aunque el rol lo conceda. Roles, alcance, límites y segregación de
funciones: [ADR-0011](docs/adr/0011-autorizacion-roles-alcance.md).

**Usuarios.** Además del token, la Api exige que el usuario esté registrado en el tenant y no esté bloqueado (403
`user.not_registered` / `user.blocked`). Invitar, bloquear y la política de 2FA necesitan `Erp.Worker` en marcha, que es
quien habla con Keycloak; los correos se ven en Mailpit (http://localhost:8025). Diseño en
[ADR-0006](docs/adr/0006-keycloak-identidad.md).

**Configuración.** `appsettings.json` → `appsettings.Development.json` (valores locales que coinciden con
`deploy/local/.env.example`) → variables de entorno, que tienen prioridad:

| Clave | Variable de entorno | Uso |
|-------|---------------------|-----|
| `ConnectionStrings:Platform` | `ConnectionStrings__Platform` | Base `erp_catalog` (plataforma), rol `erp_app` |
| `ConnectionStrings:Erp` | `ConnectionStrings__Erp` | Base `erp_shard_01` (tenants), rol `erp_app`; en el Migrator, rol `erp_migrator` |
| `ConnectionStrings:Redis` | `ConnectionStrings__Redis` | `localhost:6379,password=...` |
| `ConnectionStrings:RabbitMq` | `ConnectionStrings__RabbitMq` | `amqp://usuario:clave@localhost:5672/erp` |
| `Messaging:RetryCooldowns`, `Messaging:ScheduledRetries` | `Messaging__RetryCooldowns__0`, ... | Esperas entre reintentos de un mensaje; opcionales |
| `PartitionMaintenance:MonthsAhead`, `:Interval` | `PartitionMaintenance__MonthsAhead`, ... | Particiones mensuales por adelantado (Erp.Worker); por defecto 3 meses, cada día |
| `Authentication:Authority` | `Authentication__Authority` | URL del realm (emisor), p. ej. `http://localhost:8080/realms/erp` |
| `Authentication:Audience` | `Authentication__Audience` | Audiencia esperada; por defecto `erp-api` |
| `Authentication:RequireHttpsMetadata` | `Authentication__RequireHttpsMetadata` | `true` salvo en desarrollo local |
| `Authentication:MaxAccessTokenLifetime` | `Authentication__MaxAccessTokenLifetime` | Vida máxima aceptada de un token; por defecto 15 minutos |
| `Identity:KeycloakAdmin:*` | `Identity__KeycloakAdmin__BaseUrl`, ... | Cuenta de servicio para administrar usuarios |
| `Identity:Invitations:WebUrl`, `:LifespanHours` | `Identity__Invitations__WebUrl`, ... | A dónde vuelve el invitado y cuánto vale el enlace (48 h) |
| `Identity:EventImport:Enabled`, `:IntervalSeconds` | `Identity__EventImport__Enabled`, ... | Copia de eventos de Keycloak; solo en Erp.Worker, cada 15 s |
| `Identity:UserCacheSeconds` | `Identity__UserCacheSeconds` | Lo máximo que la Api tarda en notar un bloqueo; 10 s |
| `Rules:SampleDefinition` | `Rules__SampleDefinition` | Tipo de reglas de ejemplo para probar la pantalla; `true` solo en Development |
| `Currencies:SimulatedProvider` | `Currencies__SimulatedProvider` | Fuente de tasas con valores inventados; `true` solo en Development (Api y Worker) |
| `Currencies:RateFeed:Enabled`, `:IntervalMinutes` | `Currencies__RateFeed__Enabled`, ... | Carga automática de tasas; solo en Erp.Worker, cada 60 min |
| `Organization:SampleDocumentTypes` | `Organization__SampleDocumentTypes` | Tipos de documento de ejemplo para configurar series; `true` solo en Development |
| `Parties:SampleTaxAttributes` | `Parties__SampleTaxAttributes` | Atributos fiscales de ejemplo para probar la ficha de terceros; `true` solo en Development |
| `Catalog:SampleTaxCategories` | `Catalog__SampleTaxCategories` | Categorías fiscales de ejemplo para probar la ficha de producto; `true` solo en Development |
| `Localization:Fiscal:AllowSimulated` | `Localization__Fiscal__AllowSimulated` | Permite el proveedor simulado de documentos electrónicos en cualquier tenant; `true` solo en Development. En los demás ambientes lo usan solo los tenants de prueba |
| `Localization:Fiscal:Accounts:<proveedor>:Secrets:<clave>` | `Localization__Fiscal__Accounts__<proveedor>__Secrets__<clave>` | Credenciales del dueño del ERP con un proveedor fiscal (contrato predeterminado). Secreto del despliegue, solo en Erp.Api y Erp.Worker |
| `Organization:NumberingAlerts:Enabled`, `:IntervalMinutes` | `Organization__NumberingAlerts__Enabled`, ... | Avisos de series por agotarse o vencer; solo en Erp.Worker, cada 60 min |
| `OTEL_EXPORTER_OTLP_ENDPOINT` | igual | Endpoint OTLP; vacío = no exporta |
| `OTEL_SERVICE_NAME` | igual | Opcional; por defecto `erp-api` / `erp-worker` |

### 4. Frontend

Con Keycloak arriba (paso 1) y, opcionalmente, la Api (paso 3):

```bash
cd web
npm install
npm run dev        # http://localhost:5173 — usuario "dev", contraseña KEYCLOAK_DEV_USER_PASSWORD de deploy/local/.env
```

`npm run lint | typecheck | test | e2e` y `npm run gen:api` (cliente tipado desde el OpenAPI de la Api, versionado en
`src/Host/Erp.Api/openapi/Erp.Api.json`; en Development la Api lo publica en `/openapi/v1.json`). Detalles,
estructura, atajos y decisiones en [web/README.md](web/README.md).

> Si el repositorio está en una carpeta sincronizada (Google Drive, OneDrive…) y el build falla con
> `MSB4018` por un archivo bloqueado en `bin/`, excluye `bin/` y `obj/` de la sincronización o compila con
> `--artifacts-path` hacia una carpeta fuera de ella.

## Integración continua

[.github/workflows/ci.yml](.github/workflows/ci.yml) corre en cada pull request y en cada push a `main` (sin despliegues):

| Job | Qué hace |
|-----|----------|
| Build y pruebas (.NET) | Restaura con caché de NuGet, compila en Release con warnings como errores y corre las pruebas unitarias, de integración y de conformidad de los paquetes de país (Testcontainers con el Docker del runner). Publica TRX, cobertura (coverlet) e informe HTML como artefacto, y el resumen en el job y en un comentario del PR. |
| Pruebas de arquitectura | Job aparte; márquelo como **obligatorio** en la protección de `main` (Settings → Rules). |
| Frontend (web/) | `npm ci`, `lint`, `typecheck`, `test` y verificación de que el cliente de Api generado coincide con el OpenAPI versionado, con caché de npm. El e2e de Playwright (necesita Keycloak) se corre en local con `npm run e2e`. |
| Dependencias vulnerables | `dotnet list package --vulnerable --include-transitive` y `npm audit --omit=dev`; fallan con severidad alta o crítica. |
| CodeQL | C# y TypeScript (`security-and-quality`); TypeScript se omite mientras no haya código en `web/`. |
| Secretos (gitleaks) | Escanea todo el historial con [.gitleaks.toml](.gitleaks.toml); los hallazgos van a Code scanning. |

Para reproducir el job de pruebas en local:

```powershell
dotnet test --project tests/Erp.IntegrationTests --results-directory artifacts/test-results --coverlet --coverlet-output-format cobertura
```

[Dependabot](.github/dependabot.yml) propone actualizaciones semanales de NuGet, npm y GitHub Actions. Las acciones
van fijadas por SHA.

## Licencia

Software propietario. Todos los derechos reservados. Ver [LICENSE](LICENSE).
