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
