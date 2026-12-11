---
status: aceptado
date: 2026-12-10
---
# ADR-0003: PostgreSQL como única base de datos

## Contexto
Necesitamos transacciones ACID, aislamiento por tenant, JSON flexible para campos de país y un outbox
transaccional, sin multiplicar motores que operar.

## Decisión
PostgreSQL 17+ como única base de datos relacional: un esquema por módulo, RLS para tenancy,
`jsonb` para extensiones (`ext`) y almacenamiento del outbox de Wolverine. Redis solo como caché.

## Consecuencias
- Un solo motor que respaldar, monitorear y afinar; licencia libre.
- Tipos numéricos exactos (`numeric`) según CLAUDE.md; nunca float.
- Búsqueda avanzada o analítica masiva podrían requerir otro motor en el futuro (nuevo ADR).
