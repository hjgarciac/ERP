# ADR-0026: Compras sobre el motor de documentos

Estado: propuesto.

## Contexto
El módulo de compras necesita:
* solicitud de compra opcional y orden de compra con aprobación por reglas (monto, categoría) y segregación de funciones;
* recepción total o parcial contra la orden, con lotes, series y vencimientos, que da entrada al inventario y recalcula el
  costo promedio;
* factura de proveedor contra recepción (conciliación de 3 vías con tolerancias configurables) o directa (compra sin orden ni recepción, de servicios o de mercancía);
* devolución a proveedor y nota crédito de proveedor.

Debe respetar la base común de documentos (ADR-0022), el motor de reglas (ADR-0014, P11), el inventario y su costo
promedio (ADR-0019, ADR-0020) y la segregación de funciones (ADR-0011, P08). El costo de importación (landed cost) queda fuera del MVP.

## Decisión
1. **Seis tipos sobre `DocumentEngine`**, en el esquema `purchasing`:
   `purchasing.requisition`, `purchasing.order`, `purchasing.receipt`, `purchasing.invoice`, `purchasing.return` y
   `purchasing.credit_note`.
   * Lo propio de compras va en tablas *parte*, congeladas al emitir por `document_part_guard()`: aprobaciones, detalle de
     la línea recibida (lote, vencimiento, series), referencia del proveedor (número y fecha de su factura), costo de la
     recepción y resultado de la conciliación.
   * La orden tiene los estados `closed` (cerrar lo que no llegará; no anula) y `cancelled` (anula; solo sin recepciones).
2. **Relaciones con los vínculos del motor**: solicitud → orden `Convert`; orden → recepción `Fulfill`; recepción →
   factura `Invoice`; recepción → devolución y factura → nota crédito `Return`. El pendiente se calcula siempre desde los
   vínculos de documentos emitidos y no anulados, nunca con un acumulado.
3. **Aprobación de la orden por reglas**:
   * Conjunto de reglas `purchase_order_approval` sobre la definición `purchasing.order_approval`, con atributos
     `order.total`, `order.currency`, `branch.code`, `line.category` (id de la categoría) y `line.category_total`.
     Una regla que se cumple da `approval_required`.
   * Sin conjunto publicado, ninguna orden requiere aprobación.
   * Si lo requiere, emitir falla con `purchasing.order.approval_required` y el borrador queda guardado. La aprobación la
     pide quien crea la orden y la decide otra persona con `purchasing.order.approve` dentro de su límite de monto
     (`MaxApprovalAmount`); quien la creó no puede aprobarla (`auth.creator_cannot_approve`). Un solo nivel en el MVP.
   * La aprobación cubre un monto y una moneda: si la orden cambia por encima de lo aprobado, se vuelve a pedir.
4. **Recepción e inventario**: el efecto de emisión de la recepción llama a `IInventoryApi` (Contracts) con
   `MovementKind.PurchaseReceipt`, por línea inventariable, con lote, vencimiento y series. El costo unitario por unidad
   base y en moneda de la empresa es `neto de la línea × tasa / cantidad base`, redondeado a 8 decimales; Inventario
   recalcula el promedio en la misma transacción. Exceder lo pendiente falla con `purchasing.line.exceeds_pending`.
5. **Punto de extensión del landed cost**: `IReceiptCostAdjuster` recibe la recepción y sus líneas y devuelve un costo
   adicional por unidad base. No hay implementación registrada en el MVP; la recepción guarda en `receipt_cost` el costo de
   compra, el adicional y el total que entró al inventario, para que el prorrateo futuro quede trazable.
6. **Conciliación de 3 vías**:
   * Por línea de factura se compara la cantidad con lo recibido sin facturar ni devolver, y el precio unitario neto con el
     de la orden.
   * Las tolerancias son parámetros de empresa en porcentaje: `purchasing.match.quantity_tolerance_percent` y
     `purchasing.match.price_tolerance_percent` (por defecto 0).
   * Solo bloquea cobrar de más (precio o cantidad por encima de la tolerancia): facturar menos es válido. La emisión falla
     con `purchasing.invoice.match_failed`, con línea, valor esperado, facturado, variación y tolerancia.
   * El número de la factura del proveedor es obligatorio y único por proveedor.
   * La factura directa (compra directa, sin orden ni recepción) admite servicios y mercancía: al emitirla, sus líneas
     inventariables entran al inventario como una recepción (`MovementKind.PurchaseReceipt`, con lote, vencimiento y series)
     y no se concilian. Las líneas que vienen de una recepción no vuelven a entrar.
7. **Devolución y nota crédito**: la devolución saca del inventario (`MovementKind.PurchaseReturn`) contra la recepción, con
   lote y series; la nota crédito se emite contra la factura y no puede superar lo facturado ni su precio.
8. **Pantallas**: «Pendientes por recibir» (órdenes emitidas de la sucursal con su avance) y «Recepción rápida»: cada
   lectura del código de barras llama a `GET /orders/{id}/scan` y suma la cantidad del empaque leído (unidad o caja) a su
   línea; si el producto maneja lotes o series, el foco pasa a ese campo. Ctrl+Enter emite con `Idempotency-Key`.
   Además: «Órdenes de compra» (lista, nueva orden y emisión; si requiere aprobación, la orden queda en borrador y se
   solicita desde ahí), «Facturas de proveedor» (lista, «Facturar recepciones» y «Compra directa») y «Aprobaciones de
   compra». Los productos se buscan con `GET /purchasing/products/lookup` (código de barras exacto con su unidad, o SKU y
   nombre). Órdenes y facturas en borrador se editan en su misma pantalla de captura; no si sus líneas vienen de otro
   documento (las fija el vínculo).

## Consecuencias
* Positivas:
  * Compras hereda del motor numeración, inmutabilidad, impuestos y pendientes.
  * La aprobación se configura sin programar (reglas versionadas) y deja rastro por documento.
  * El landed cost entrará como una implementación de `IReceiptCostAdjuster`, sin tocar la recepción.
* Negativas:
  * Un solo nivel de aprobación; las cadenas de aprobadores quedan para después.
  * La categoría en las reglas se expresa con su id, no con su código.
  * Devoluciones y notas crédito solo existen por Api en el MVP; la devolución de mercancía de una compra directa
    (sin recepción) aún no se admite.

## Confirmación
* Pruebas de integración en `tests/Erp.IntegrationTests/Purchasing`:
  * la recepción parcial actualiza lo pendiente y la lista de pendientes por recibir;
  * la diferencia de precio fuera de tolerancia bloquea la factura y dentro de ella la deja emitir;
  * el costo promedio es correcto tras dos recepciones a distinto costo (con descuento y en caja);
  * aprobación por reglas, segregación de funciones, permiso denegado, alcance de sucursal y aislamiento entre tenants.
* Pruebas unitarias de la conciliación, del costo de recepción y de la aprobación en `tests/Erp.UnitTests/Purchasing`.
* Pruebas de las pantallas en `web/src/features/purchasing`.
