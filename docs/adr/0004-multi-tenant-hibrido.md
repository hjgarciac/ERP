---
status: aceptado
date: 2026-12-10
---
# ADR-0004: Multi-tenant híbrido (base compartida con RLS + base dedicada)

## Contexto
La mayoría de clientes son pymes (costo por tenant bajo); algunos exigen aislamiento físico,
residencia de datos o tienen volumen alto.

## Decisión
Por defecto, base compartida: `tenant_id` como primera columna de PK e índices, filtro global de EF Core
y políticas RLS con `current_setting('app.tenant_id')`. Opcionalmente, un tenant puede tener base dedicada
con el mismo esquema; un catálogo de tenants resuelve la cadena de conexión.

## Consecuencias
- Mismo código y migraciones para ambos modos; el Migrator recorre todas las bases.
- Defensa en profundidad obligatoria y pruebas de fuga entre tenants en cada endpoint.
- Mover un tenant de compartida a dedicada requiere una herramienta de exportación/importación.
- `tenant_id` nunca se acepta desde el body; viaja en el token y en headers de mensajes.
