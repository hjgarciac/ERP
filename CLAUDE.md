# CLAUDE.md — ERP SaaS multi-país

## Producto
ERP SaaS multi-tenant y multi-país (inicio: Colombia; luego Venezuela). Módulos: plataforma, terceros,
catálogo, inventario, ventas, compras, cartera, monedas, impuestos (motor de reglas), reportes,
integraciones y localización. Todo lo específico de un país, empresa o sector se CONFIGURA; no se programa
en el núcleo.

## Stack (decidido, no cambiar sin ADR)
- Backend: .NET 10 (LTS), ASP.NET Core Minimal APIs, C# con nullable habilitado y warnings como errores.
- Datos: PostgreSQL 17+, EF Core 10 (Npgsql) para escritura; Dapper para consultas de lectura pesadas.
- Mensajería: Wolverine con outbox transaccional en PostgreSQL y transporte RabbitMQ.
- Caché: Redis. Identidad: Keycloak (OIDC), 2FA TOTP.
- Frontend: React 19 + TypeScript estricto + Vite, TanStack Query, TanStack Router, react-i18next,
  librería de componentes accesible (Radix/shadcn), Playwright para e2e.
- Pruebas: xUnit, FluentAssertions o Shouldly, Testcontainers, NetArchTest, FsCheck, k6.
- Observabilidad: OpenTelemetry (trazas, métricas, logs estructurados).

## Estructura del repositorio
- `src/Host/Erp.Api` – host web (único proceso HTTP).
- `src/Host/Erp.Worker` – host de workers (consumidores de colas, trabajos).
- `src/BuildingBlocks/*` – kernel compartido: tenancy, outbox, auditoría, errores, paginación, motor de reglas.
- `src/Modules/<Modulo>/Erp.Modules.<Modulo>` – implementación del módulo (Domain, Application,
  Infrastructure, Endpoints como carpetas).
- `src/Modules/<Modulo>/Erp.Modules.<Modulo>.Contracts` – lo ÚNICO que otros módulos pueden referenciar
  (interfaces, DTOs, eventos de integración).
- `src/Localization/Erp.Localization.<ISO>` – paquetes de país (datos + plugins). Para agregar uno: `_Template/README.md`.
- `src/Localization/Erp.Localization.Abstractions` – interfaces públicas de los paquetes; es núcleo.
- `web/` – frontend React.  `tests/` – pruebas.  `docs/adr/` – decisiones.  `deploy/` – compose, IaC, Helm.

## Reglas de arquitectura (verificadas por pruebas en CI)
1. Un módulo solo referencia `*.Contracts` de otros módulos y `BuildingBlocks`. Nunca su implementación.
2. Cada módulo tiene su propio esquema de BD (`inventory`, `sales`, ...) y su propio DbContext.
   Prohibido hacer JOIN entre esquemas de módulos desde código de negocio; usar Contracts o eventos.
3. El núcleo NUNCA menciona un país, impuesto, organismo o formato legal concreto (IVA, DIAN, SENIAT, UVT...).
   Eso vive en `src/Localization/*`.
4. Ningún llamado externo (HTTP, correo, organismo fiscal) dentro de la transacción de negocio:
   se publica un evento por outbox y lo procesa un worker.
5. Capas dentro de un módulo: Endpoints → Application (comandos/consultas) → Domain ← Infrastructure.
   El dominio no depende de EF Core ni de ASP.NET.

## Multi-tenancy (obligatorio)
- Toda tabla de negocio tiene `tenant_id uuid not null` como primera columna de la PK compuesta
  `(tenant_id, id)` y como primera columna de cada índice.
- Defensa en profundidad: filtro global de EF Core por tenant + políticas RLS de PostgreSQL
  (`current_setting('app.tenant_id')`) + pruebas de fuga entre tenants.
- El contexto de tenant viaja en cada request (claim del token) y en cada mensaje de cola (header).
- Nunca aceptar `tenant_id` desde el body de una petición.

## Modelado de datos
- PKs: UUID v7 (`Guid.CreateVersion7()`); tablas de altísimo volumen: `bigint` identity + tenant_id.
- Dinero: `numeric(19,4)`; precios y costos unitarios `numeric(24,8)`; cantidades `numeric(19,6)`;
  factores de UoM `numeric(19,10)`; tasas de cambio `numeric(24,10)`. En C#: `decimal`. NUNCA float/double.
- Redondeo explícito con la política de la moneda/impuesto; diferencias de redondeo en línea explícita.
- Instantes: `timestamptz` en UTC. Fechas contables/fiscales: `date` en la zona horaria de la sucursal.
- Auditoría: `created_at/by`, `updated_at/by` en todas las tablas; cambios relevantes a `audit.audit_log`.
- Soft delete solo en maestros. Documentos emitidos son INMUTABLES: se corrigen con otro documento.
- Concurrencia: `xmin`/row_version optimista en maestros; stock con UPDATE condicionado atómico;
  consecutivos con `UPDATE ... RETURNING` al EMITIR (nunca al crear borrador).
- Configuración fiscal y reglas: siempre con `valid_from`/`valid_to` y versión; el documento guarda la versión usada.
- Campos de país o personalizados: columna `ext jsonb` validada por JSON Schema.
- Nombres en inglés y snake_case en BD; textos visibles siempre por clave de traducción (es-CO por defecto).

## API
- REST bajo `/api/v1/...`; errores como ProblemDetails (RFC 9457) con códigos de error estables.
- Toda escritura acepta header `Idempotency-Key`.
- Listas con paginación por cursor (keyset), nunca OFFSET.
- Autorización por permiso `modulo.recurso.accion` + derecho del plan + alcance de datos (empresa/sucursal/almacén).
- OpenAPI generado y versionado; el frontend genera su cliente a partir de él.

## Pruebas (definición de terminado de cualquier tarea)
- Unitarias para reglas de dominio; integración con Testcontainers (PostgreSQL real, no in-memory).
- Todo endpoint nuevo: prueba de permiso denegado y prueba de aislamiento entre tenants.
- Casos borde de dinero/stock/concurrencia como pruebas explícitas con nombre descriptivo.
- `dotnet build` sin warnings, `dotnet test` en verde, `npm run lint && npm run test` en verde en `web/`.
- Migraciones EF generadas y revisadas; compatibles hacia atrás (expand/contract).

## Comandos
- Entorno local: `docker compose -f deploy/local/compose.yaml up -d`
- Backend: `dotnet build`, `dotnet test`, `dotnet run --project src/Host/Erp.Api`
- Migraciones: `dotnet run --project tools/Erp.Migrator -- up` (nunca al arrancar la app)
- Frontend: `cd web && npm run dev | lint | test | e2e`

## Forma de trabajar
- Antes de codificar algo no trivial, presenta un plan breve y los archivos que vas a tocar.
- Commits pequeños con Conventional Commits en español o inglés (`feat(inventory): ...`).
- No agregues dependencias nuevas sin justificarlas en el PR; nada con licencia comercial sin ADR.
- No inventes datos legales o fiscales: usa valores de ejemplo marcados `// TODO-LEGAL`.
- Si una tarea exige romper una regla de este archivo, detente y pregunta.
- Al terminar: resume qué cambió, cómo se probó y qué quedó pendiente.
