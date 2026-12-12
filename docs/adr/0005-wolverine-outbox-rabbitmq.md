---
status: aceptado
date: 2026-12-10
---
# ADR-0005: Wolverine + outbox transaccional + RabbitMQ

## Contexto
Ningún llamado externo puede ocurrir dentro de la transacción de negocio, y los módulos deben
comunicarse por eventos sin perder mensajes.

## Decisión
Wolverine como bus/mediador con outbox e inbox transaccionales persistidos en PostgreSQL, y RabbitMQ
como transporte entre procesos. Los handlers externos corren en Erp.Worker.

## Consecuencias
- Publicación de eventos atómica con la escritura de negocio; entrega al menos una vez.
- Los consumidores deben ser idempotentes.
- Cada mensaje lleva el tenant en un header; el handler restablece el contexto de tenant.
- Dependencias libres (MIT / MPL 2.0); una pieza más que operar (RabbitMQ).

## Detalles de implementación (2026-12-11)
- **Outbox en el shard del tenant**, para compartir transacción con sus datos. Wolverine crea un almacén por tenant; aquí
  sus "tenants" son los shards (`ShardMessageStore`), o cada tenant abriría su propio pool y sus propios agentes. Un
  mensaje sin tenant válido se guarda en la base de plataforma y termina en la cola de errores.
- **Las tablas de mensajería las crea una migración** (esquema `wolverine`): la aplicación no tiene DDL. Son técnicas y no
  llevan `tenant_id` ni RLS; el tenant va dentro del mensaje. `MessagingStorageTests` falla si una versión nueva de
  Wolverine espera otro esquema.
- **Wolverine 6.x, no 7**: `WolverineFx.Postgresql` 7 exige Npgsql 11 y el proveedor de EF Core 10 está compilado para
  Npgsql 10. Subir a 7 junto con una versión de EF Core que use Npgsql 11.
- **Papeles**: Erp.Api solo publica; Erp.Worker consume y reenvía lo que quedó pendiente. Si un proceso cae entre el commit
  y el envío, el Worker lo reenvía cuando su nodo se da por muerto (en el orden de un minuto).
- **Reintentos** (`Messaging:RetryCooldowns` y `Messaging:ScheduledRetries`): inmediatos con pausa y luego programados;
  después, `erp.integration-events.errors`. Los errores de dominio y de validación van directos, sin reintento.

Pendiente: pregenerar el código de los handlers en el build de producción y validar los bloqueos de sesión de Wolverine
(elección de líder) con PgBouncer en modo transacción; hasta entonces, `ConnectionStrings:Platform` debe conectar directo
a PostgreSQL.
