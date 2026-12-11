# src/Host

Procesos ejecutables del sistema. Solo componen módulos; no contienen lógica de negocio.

- `Erp.Api` – host web, único proceso HTTP (ASP.NET Core Minimal APIs, `/api/v1/...`).
- `Erp.Worker` – host de workers: consumidores de colas (Wolverine/RabbitMQ), outbox y trabajos programados.

Se crean en P02.
