## Qué cambia

<!-- Resumen del cambio y por qué. Enlaza el ADR si toca una decisión de arquitectura o agrega dependencias. -->

## Cómo se probó

<!-- Pruebas nuevas o modificadas y comandos ejecutados (dotnet test, npm run test, prueba manual con el entorno local). -->

## Checklist (CLAUDE.md)

Marca lo que aplica; si algo no aplica, escribe "N/A" y el motivo.

**Multi-tenancy**
- [ ] Tablas nuevas con `tenant_id` como primera columna de la PK y de cada índice, filtro global de EF y política RLS.
- [ ] El tenant sale del token o del header del mensaje; nunca del body.
- [ ] Sin SQL crudo ni Dapper que salte el contexto de tenant; sin JOIN entre esquemas de módulos.

**Permisos y API**
- [ ] Cada endpoint nuevo exige `.RequirePermission("modulo.recurso.accion")` (con alcance si filtra por empresa, sucursal o almacén) y el permiso está declarado con su clave de traducción y funcionalidad de plan.
- [ ] Escrituras aceptan `Idempotency-Key`; listas con paginación por cursor; errores como ProblemDetails con código estable.
- [ ] Textos visibles por clave de traducción (es-CO por defecto).

**Datos y migraciones**
- [ ] Migraciones EF generadas y revisadas, compatibles hacia atrás (expand/contract), aplicadas solo con `tools/Erp.Migrator`.
- [ ] Dinero, cantidades y tasas como `decimal`/`numeric` con la escala de CLAUDE.md; redondeo explícito.
- [ ] Documentos emitidos inmutables; fechas fiscales en la zona horaria de la sucursal.
- [ ] Ningún llamado externo dentro de la transacción (outbox + worker).
- [ ] Nada específico de un país, impuesto u organismo en el núcleo; datos legales de ejemplo marcados `// TODO-LEGAL`.

**Pruebas**
- [ ] Unitarias para las reglas de dominio e integración con Testcontainers.
- [ ] Endpoints nuevos: prueba de permiso denegado y prueba de aislamiento entre tenants.
- [ ] Casos borde de dinero, stock y concurrencia con nombre descriptivo.
- [ ] `dotnet build` sin warnings y `dotnet test` en verde; en `web/`, `npm run lint && npm run typecheck && npm run test`.

**Dependencias**
- [ ] Dependencias nuevas justificadas en este PR; ninguna con licencia comercial sin ADR.

## Pendiente

<!-- Lo que queda fuera de este PR. -->
