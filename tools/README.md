# tools

Herramientas de desarrollo y operación que no forman parte del runtime.

- `Erp.Migrator` – aplica migraciones EF de todos los módulos (`dotnet run --project tools/Erp.Migrator -- up`).
  Las migraciones nunca se ejecutan al arrancar la app. Primero el catálogo (`ConnectionStrings:Platform`), luego
  todos los shards registrados en `platform.tenant_database` en paralelo (`--parallelism`, por defecto 4), con
  reintento de errores transitorios (`--max-attempts`) y registro por base. `-- status` muestra la versión aplicada y
  las migraciones pendientes de cada base sin cambiar nada. Los shards de `Migrator:Shards` se registran en el
  catálogo con `up`.
