# ADR-0021: Importación y exportación de archivos

Estado: aceptado (P18).

## Contexto
La sección 14 del plan (Migración) pide plantillas por entidad (terceros, productos, unidades alternas, listas de precios,
saldos de inventario por lote) con validación previa, reporte de errores por fila, asistente con mapeo guardable, modo
simulación y carga asíncrona por lotes. Hay que aguantar 50.000 filas sin agotar la memoria y sin bloquear la interfaz.

## Decisiones
1. **Librería**: `DocumentFormat.OpenXml` 3.5.1 (MIT, Microsoft), sin ClosedXML. La lectura usa SAX (`OpenXmlReader`) y la
   escritura `OpenXmlWriter`, en streaming: la memoria no crece con el archivo (prueba con 50.000 filas). ClosedXML arma el
   libro entero en memoria y depende de SixLabors.Fonts, que desde la 2.x tiene licencia dividida. Para CSV se usa un
   lector RFC 4180 propio (sin dependencias) que acepta `,` o `;`, UTF-8 con o sin BOM y Latin-1 de hojas antiguas.
2. **Framework en `Erp.BuildingBlocks/DataTransfer`**: el módulo declara una `ImportDefinition` (clave, permiso, campos
   tipados con nombre y ayuda traducibles, opciones del trabajo, columnas clave, `AllowPartial`, tamaño de lote) y un
   `IImportHandler` con `ValidateAsync(batch)` y `ApplyAsync(batch, commit)`. La plantilla xlsx (hoja de datos con
   validaciones de lista, número, fecha y largo; hoja oculta con las listas largas; hoja de instrucciones) se genera desde
   la definición y se traduce al idioma del usuario.
3. **Simulación = la carga real revertida** (`ImportExecution.RunAsync`): cada fila válida corre el MISMO caso de uso del
   módulo (`ProductAdministration.CreateAsync`, `PartyAdministration.CreateAsync`, `StockLedger`...) dentro de un savepoint;
   si falla (resultado de error, `DomainException` o `DbUpdateException`) se revierte solo esa fila y se anota el error con
   su columna. La simulación revierte la transacción entera al final; la carga confirma junto con la marca del lote. Así
   el reporte de la simulación es exactamente lo que pasará al cargar, sin duplicar reglas de negocio en validadores.
   Precio: cada fila se procesa dos veces (simular y cargar). En la prueba de integración local (PostgreSQL en Docker),
   simular y cargar 50.000 productos tomó unos 7 minutos en total, en el worker y sin bloquear la Api.
4. **Tablas en `infra`** (migración `20261217120000_AddDataTransfer`, todas con `tenant_id` primero en PK e índices, RLS y
   columnas de auditoría): `transfer_file` (archivos con caducidad), `import_job`, `import_error` (fila, columna, código,
   mensaje, valor, argumentos, fase), `import_mapping` (por usuario y definición) y `export_job`. Igual que el outbox y la
   auditoría, son tablas transversales de `infra`, no de un módulo (regla 2). Los errores se insertan con un solo
   `INSERT ... SELECT FROM unnest(...)` por lote: PostgreSQL no admite `COPY FROM` en tablas con RLS.
5. **Flujo**: subida (cuerpo binario, máximo configurable) → `uploaded` → simulación en el worker (`validation_queued` →
   `validating` → `validated`) → reporte de errores (pantalla paginada por cursor y archivo CSV/xlsx) → confirmación →
   `import_queued` → `importing` → `completed` / `completed_with_errors` / `failed` / `cancelled`. Confirmar con errores
   solo si la definición permite carga parcial (los saldos iniciales no: todo o nada). Las filas duplicadas por columnas
   clave dentro del archivo se reportan en la simulación.
6. **Reanudable y exactamente una vez**: el lote se aplica en la transacción del módulo y, dentro de ella,
   `commit.CompleteAsync(transaction)` bloquea la fila del trabajo, comprueba que `next_row` sea el esperado y guarda
   errores y contadores. Si otro worker ya avanzó (arriendo vencido y retomado), lanza `ImportBatchSupersededException` y
   todo el lote se revierte. Un worker caído a mitad de la carga deja hechos solo los lotes confirmados; otro lo retoma
   desde `next_row` cuando vence el arriendo (`lease_until`). Probado cancelando el worker a mitad de una carga.
7. **Worker**: `DataTransferPolling` (en `Erp.Worker`, `DataTransfer:WorkerEnabled`) sondea los tenants activos, toma
   trabajos con `FOR UPDATE SKIP LOCKED` y arriendo, y corre con el usuario que creó el trabajo (`ActingUser.ActAs`): la
   auditoría, los permisos (se vuelven a comprobar al tomarlo) y el alcance por almacén son los suyos. La Api solo crea y
   consulta trabajos; nunca procesa archivos en la petición. Pendiente: avisar al worker por outbox en vez de sondear.
8. **Mapeo de columnas**: si los títulos del archivo no son los de la plantilla (por nombre del campo o su traducción, sin
   tildes ni mayúsculas), el usuario indica la columna de cada campo y puede guardar el mapeo con un nombre para reusarlo.
9. **Saldos iniciales**: movimientos `MovementKind.OpeningBalance` con la fecha de corte (opción del trabajo), lote,
   vencimiento, seriales y costo por unidad BASE (como todo el libro de inventario), con
   `StockSource("inventory.opening_balance", id determinista del trabajo y la fila)`. El parámetro de empresa
   `inventory.opening_balances.lock_after_first_document` (por defecto `true`) los rechaza cuando la empresa ya tiene un
   movimiento de otro tipo. Permiso propio `inventory.opening_balance.import` y alcance por almacén.
10. **Exportación**: los módulos registran un `IExportSource` por lista, que recorre su consulta paginada por cursor con
    los mismos filtros de la pantalla; el worker escribe CSV (separador según el idioma, protegido contra fórmulas) o xlsx
    en streaming a `transfer_file`, con caducidad (`DataTransfer:FileRetentionDays`). La `DataTable` del frontend ofrece
    "Exportar todo" (Excel o CSV) como trabajo asíncrono; el CSV de la página visible sigue siendo inmediato.
11. **Visibilidad**: un trabajo, sus errores y sus archivos solo los ve quien lo creó (404 para cualquier otro usuario o
    tenant). El menú "Importar y exportar" no exige permiso propio: muestra solo las importaciones y listas permitidas.

## Consecuencias
- Agregar una importación es declarar campos y llamar al caso de uso existente; la validación y el reporte salen gratis.
- La simulación cuesta lo mismo que la carga. Si un módulo necesita más velocidad, puede implementar `ApplyAsync` con
  escritura masiva propia manteniendo el contrato de `commit.CompleteAsync`.
- Los textos de los errores por fila se traducen en el cliente por su código (`errors:<código>`), con el mensaje del
  servidor como respaldo.
