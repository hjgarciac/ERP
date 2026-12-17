---
status: propuesto
date: 2026-12-16
---
# ADR-0020: Costo promedio, kardex, documentos de inventario y cierre de periodo

## Contexto
ADR-0019 dejó el libro con cantidades y el costo solo en las entradas. Hace falta valorar cada salida, aguantar documentos con fecha
anterior a otros ya registrados, explicar cualquier saldo con su kardex y cerrar meses sin que nadie registre movimientos dentro.
Además, inventario necesita documentos propios: ajustes, conteos físicos y transferencias que tardan en llegar.

## Decisión
- **Promedio ponderado por llave de costo** (`product_cost`): producto + empresa, o producto + almacén si el parámetro
  `inventory.costing.scope` de la empresa vale `warehouse`. Se lleva la cantidad y el **valor** (no solo el promedio): sacar todo deja
  exactamente valor 0, sin residuos de redondeo. Promedio y último costo con 8 decimales; valores con 4.
- **Cada movimiento guarda su valor con signo** (`stock_movement.value`), su llave (`cost_id`), cómo se valoró (`cost_basis`: `document`,
  `average` o `transfer`) y la empresa. Las salidas toman el promedio vigente; las dos patas de una transferencia se enlazan con `pair_id`
  y la entrada vale lo que salió.
- **Saldo negativo**: si no alcanza, la salida se valora al último costo y la llave queda marcada (`recost_from`). Al entrar mercancía se
  encola el recosteo desde esa fecha. Una entrada sobre saldo negativo fija el promedio a su propio costo.
- **Documentos retroactivos sin reescribir el libro**: si llega un movimiento con fecha anterior al último de su llave, se encola un
  recálculo (`cost_recalculation`, una fila pendiente por llave, la fecha más antigua gana). Un worker (`CostRecalculationPolling`,
  `Inventory:CostRecalculation`) lo procesa por producto: parte de la última instantánea de costo anterior a la fecha, reproduce los
  movimientos en orden de fecha contable e id (`CostReplay`, dominio puro) y escribe **revalorizaciones** (`cost_revaluation`) en lugar de
  modificar el libro, que sigue siendo inmutable. El valor vigente de un movimiento es el de su última revalorización o el suyo.
  Si cambió alguna salida ya registrada se crea una alerta (`inventory_alert`, `cost_recalculated`) con la diferencia. El recálculo
  sigue a las entradas por transferencia de otras llaves.
- **`cost_layer` existe para PEPS (fase 2)** y hoy no se llena. Cambiar de método será otra llave de costo, no otra tabla.
- **Cierre de periodo por empresa y mes** (`inventory_period`): en orden, sin recálculos pendientes ni ajustes por aprobar del mes, y solo
  meses terminados en todas las zonas horarias (UTC−12). Toma instantáneas de saldo (`stock_snapshot`) y de costo (`cost_snapshot`).
  Mover con fecha en un mes cerrado falla con `inventory.period_closed`; un candado de asesoría (compartido para movimientos,
  exclusivo para cerrar o reabrir) impide que algo se cuele mientras se cierra. Reabrir exige `inventory.period.reopen` (sin rol por
  defecto), un motivo y solo el último mes cerrado; borra sus instantáneas y queda en `audit.security_log`
  (`inventory.period_reopened`).
- **Kardex** = saldo inicial de la última instantánea anterior a la fecha + movimientos posteriores, cada uno con el saldo en cantidad y
  valor (vigente) que deja. Paginado por cursor `(fecha contable, id)`: cada página empieza con el saldo en que terminó la anterior.
- **Ajustes** (`stock_adjustment`) con motivo; si el parámetro `inventory.adjustments.approval_required` lo pide, quedan por aprobar
  (un nivel, con segregación: quien crea no aprueba). Sin aprobación se registran al crearlos.
- **Conteos físicos** (`stock_count`): la hoja congela la cantidad teórica por almacén, ubicación o categoría al crearla. Las capturas
  suman (o reemplazan) por código de barras o producto; una línea que aparece después toma como teórico el saldo menos lo movido desde
  el congelamiento. Conciliar cierra la captura; ajustar crea el ajuste de las diferencias (motivo `physical_count`).
- **Transferencias en dos pasos** (`stock_transfer`): despachar mueve del origen al almacén de tránsito de la empresa (conserva el costo) y
  anota `in_transit` en el destino; cada recepción, total o parcial, mueve de tránsito al destino. Lo que no llega se cierra con un
  ajuste en tránsito (motivo `transfer_difference`) que siempre requiere aprobación.

## Consecuencias
- Con costeo por empresa, transferir no cambia el costo; con costeo por almacén, la entrada al tránsito y al destino lleva el costo de salida.
- Un recálculo largo bloquea la llave de costo de ese producto mientras dura; los documentos de ese producto esperan.
- Productos con series no se transfieren en dos pasos, ni se cuentan ni ajustan con estos documentos todavía.
- Los movimientos anteriores a esta versión no tienen llave de costo y no se recostean; su kardex usa el costo que traían.
- El cierre reproduce el mes de cada llave en memoria: aceptable por empresa y mes; si crece, por lotes de productos.
- `Erp.Worker` debe correr para que los retroactivos y los negativos se recosteen; sin él quedan pendientes y bloquean el cierre.

## Confirmación
`tests/Erp.UnitTests/Inventory/CostingTests.cs` (promedio con 3 entradas y 2 salidas, redondeo, negativos, reproducción retroactiva) y
`tests/Erp.IntegrationTests/Inventory`: `CostingTests` (promedio, retroactivo con alerta, negativo recosteado) e
`InventoryDocumentsApiTests` (transferencia parcial en origen, tránsito y destino; documento en periodo cerrado rechazado y reapertura
auditada; kardex que cuadra con el saldo en todas las pruebas; conteo; permisos y aislamiento entre tenants).
