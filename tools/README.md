# tools

Herramientas de desarrollo y operación que no forman parte del runtime.

- `Erp.Migrator` – aplica migraciones EF de todos los módulos (`dotnet run --project tools/Erp.Migrator -- up`).
  Las migraciones nunca se ejecutan al arrancar la app. Primero el catálogo (`ConnectionStrings:Platform`), luego
  todos los shards registrados en `platform.tenant_database` en paralelo (`--parallelism`, por defecto 4), con
  reintento de errores transitorios (`--max-attempts`) y registro por base. `-- status` muestra la versión aplicada y
  las migraciones pendientes de cada base sin cambiar nada. Los shards de `Migrator:Shards` se registran en el
  catálogo con `up`.
- `Erp.Seeder` – llena tenants de prueba con ventas, compras, cartera y existencias sintéticas, y sus resúmenes de reportes.
  `dotnet run --project tools/Erp.Seeder -c Release -- --lines 2000000` crea un tenant y siembra 2 millones de líneas;
  `--tenants N` crea varios y `--tenant <id>` usa uno que ya existe. También `--products`, `--customers`, `--days` y
  `--parallelism`. Los datos son inventados y siempre los mismos para los mismos valores. Un tenant que no es de prueba
  exige `--force`: los documentos emitidos no se pueden borrar. `--operable archivo.json` los deja además listos para facturar por la Api
  (administrador, moneda, precios, numeración) y escribe sus ids; con `--package co` les activa ese paquete y su proveedor fiscal simulado.
  `--concurrent N` llena N tenants a la vez. Así prepara sus datos la prueba de carga ([tests/load](../tests/load/README.md)).
- `Erp.DigitalPrinterSimulator` – imprenta digital de mentira para la factura digital de Venezuela, con una página para ver lo que recibe
  ([instrucciones](Erp.DigitalPrinterSimulator/README.md)).
