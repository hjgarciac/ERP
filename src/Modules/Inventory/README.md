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
