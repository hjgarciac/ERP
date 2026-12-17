# Módulo Inventory

Movimientos, saldos, lotes, series y reservas. Las decisiones y su porqué están en
[ADR-0019](../../../docs/adr/0019-inventario.md); aquí, cómo se usa.

## Mover existencias desde otro módulo

Se referencia `Erp.Modules.Inventory.Contracts` y se pide `IInventoryApi`:

```csharp
// Antes de la transacción: valida y convierte a la unidad base. No aparta nada.
var request = StockRequest.Issue(
    MovementKind.Sale,
    new StockSource("sales.invoice", invoice.Id),
    [new StockLine(productId, new StockPlace(warehouseId, locationId), 2, "box") { LotNumber = "L-01", ReservationId = reservationId }]);
var prepared = await inventory.PrepareAsync(request, cancellationToken);
if (prepared.IsFailure) { return prepared.Error; }

await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
// ... el resto del trabajo primero: los saldos quedan bloqueados hasta el final.
var moved = await inventory.IssueAsync(prepared.Value, transaction.GetDbTransaction(), cancellationToken);
if (moved.IsFailure) { return moved.Error; }                      // inventory.insufficient_stock: se revierte todo
await transaction.CommitAsync(cancellationToken);
// moved.Value.Warnings: p. ej. lot_expired.
```

| Operación | Petición | Método |
|---|---|---|
| Entrada | `StockRequest.Receipt` | `ReceiveAsync` |
| Salida | `StockRequest.Issue` | `IssueAsync` |
| Cambio de lugar | `StockRequest.Transfer` | `TransferAsync` |
| Apartar | `StockRequest.Reservation` | `ReserveAsync` |
| Soltar | — | `ReleaseAsync` |

- Una sola llamada por operación y transacción, con todas las líneas.
- El costo de una entrada es por unidad **base**, aunque la línea vaya en cajas.
- Sin fecha contable se usa hoy en la zona horaria de la sucursal de cada almacén.
- `SuggestAsync` dice de qué ubicaciones y lotes tomar, primero lo que vence antes. No aparta nada.
- Ningún método comprueba permisos: lo hace quien los llama.

## Permitir stock negativo

Por almacén, con su casilla. Para decidirlo también por empresa, sucursal o producto se publica en `/admin/rules` un conjunto con código
`negative_stock` de tipo `inventory.negative_stock`. Condiciones: `company.tax_id`, `branch.code`, `warehouse.code` y `product.sku`;
resultado: `allowed`. Si ninguna regla se cumple vale la casilla. Con lotes o series, nunca.

## Reservas vencidas

`Erp.Worker` las suelta cada `Inventory:ReservationExpiry:IntervalSeconds` (60). Sin worker siguen apartadas.

## Consultas

`GET /api/v1/inventory/stock` (saldos por almacén, ubicación y lote) y `GET /api/v1/inventory/availability?productId=` (por almacén). Exigen
`inventory.stock.read` y solo muestran los almacenes a su alcance. Pantalla: `/inventory/stock`.

En Development, `Erp.Migrator up` crea una vez dos almacenes y tres productos de ejemplo (`EJ-…`) con existencias.

## Costo, kardex y documentos propios

Las decisiones están en [ADR-0020](../../../docs/adr/0020-costeo-kardex-y-cierres.md).

- **Costo promedio ponderado** al recibir; las salidas toman el vigente. `StockMoved.Costs` devuelve el valor y el costo unitario de cada
  línea (`LineIndex`), para que quien mueve lo lleve a su documento. Parámetro `inventory.costing.scope`: `company` (por defecto) o `warehouse`.
- **Fechas hacia atrás**: `inventory.movements.max_backdate_days` (0 = sin límite; solo el cierre). Un movimiento con fecha anterior a otros de
  su producto encola un recálculo que `Erp.Worker` procesa cada `Inventory:CostRecalculation:IntervalSeconds` (30); si cambió salidas ya
  registradas deja una alerta.
- **Kardex**: `GET /api/v1/inventory/kardex?productId=&warehouseId=&from=&to=` (`inventory.kardex.read`). Costos: `GET .../costs?productId=`.
  Alertas: `GET .../alerts`, `POST .../alerts/{id}/acknowledge`.

| Documento | Rutas (`/api/v1/inventory/...`) | Permisos |
|---|---|---|
| Ajustes | `GET/POST adjustments`, `POST adjustments/{id}/approve`, `.../reject` | `inventory.adjustment.create`, `.approve` |
| Conteos | `GET/POST counts`, `POST counts/{id}/captures`, `.../reconcile`, `.../reopen`, `.../cancel`, `.../adjust` | `inventory.count.manage`, `.capture` |
| Transferencias | `GET/POST transfers`, `POST transfers/{id}/receipts`, `.../close` | `inventory.transfer.dispatch`, `.receive` |
| Periodos | `GET periods?companyId=`, `POST periods/close`, `POST periods/reopen` | `inventory.period.close`, `.reopen` |

- Ajustes con aprobación: parámetro `inventory.adjustments.approval_required`. Quien crea no aprueba (segregación `inventory.adjustment`).
- Las transferencias en dos pasos necesitan un almacén de tipo **tránsito** en la empresa; si hay varios, se elige en el despacho.
- Las capturas del conteo aceptan `barcode` (lector USB/Bluetooth que escribe y pulsa Enter, o la cámara del móvil donde el navegador
  tiene `BarcodeDetector`). `replace: true` fija la cantidad en vez de sumarla.
- Reabrir un mes cerrado exige `inventory.period.reopen`, que ningún rol trae por defecto, y queda en la bitácora de seguridad.

Pantallas: `/inventory/kardex`, `/inventory/adjustments`, `/inventory/counts`, `/inventory/transfers`, `/inventory/periods`.
