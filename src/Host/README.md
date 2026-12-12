# src/Host

Procesos ejecutables del sistema. Solo componen módulos; no contienen lógica de negocio.

- `Erp.Api` – host web, único proceso HTTP (ASP.NET Core Minimal APIs, `/api/v1/...`).
- `Erp.Worker` – host de workers: consumidores de colas (Wolverine/RabbitMQ), outbox y trabajos programados.

Configuración común (OpenTelemetry, health checks de infraestructura) en
`src/BuildingBlocks/Erp.BuildingBlocks.Hosting`. `Erp.Api` expone `/health/live` y `/health/ready`; `Erp.Worker`
no expone HTTP y registra en el log los cambios de estado de los mismos checks.
