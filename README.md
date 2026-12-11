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
| `src/Localization` | Paquetes de país (`Erp.Localization.<ISO>`) |
| `web` | Frontend React |
| `tests` | Pruebas unitarias, de integración, de arquitectura y de carga |
| `docs/adr` | Registro de decisiones de arquitectura |
| `deploy` | Docker Compose local, IaC, Helm |
| `tools` | Herramientas (p. ej. `Erp.Migrator`) |

Las reglas de arquitectura y de modelado están en [CLAUDE.md](CLAUDE.md).

## Requisitos

- .NET SDK 10.0.x
- Node.js 22+ y npm 10+
- Docker con Docker Compose v2

## Cómo arrancar

> ⚠️ Los comandos siguientes aún no funcionan: **pendiente P02** (solución .NET, compose y frontend).

```bash
# 1. Infraestructura local (PostgreSQL, RabbitMQ, Redis, Keycloak) — pendiente P02
docker compose -f deploy/local/compose.yaml up -d

# 2. Migraciones — pendiente P02
dotnet run --project tools/Erp.Migrator -- up

# 3. Backend — pendiente P02
dotnet build
dotnet test
dotnet run --project src/Host/Erp.Api

# 4. Frontend — pendiente P02
cd web
npm install
npm run dev
```

## Licencia

Software propietario. Todos los derechos reservados. Ver [LICENSE](LICENSE).
