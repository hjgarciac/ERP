# ADR-0025: Notas crédito y débito, devoluciones y anulación de ventas

Estado: propuesto (P21).

## Contexto
La sección 10 del plan fija tres casos borde:
* **Devoluciones parciales**: la nota crédito referencia líneas de la factura. Lo devuelto en total no supera lo facturado.
  Impuestos y descuentos se prorratean con la misma regla y versión de la factura. El stock reingresa al costo de salida
  original, no al actual, ya sea a existencias, a cuarentena o como merma.
* **Anulación frente a nota crédito**: un borrador se elimina. Un emitido no transmitido se anula con motivo. Uno
  transmitido o validado solo admite nota crédito. Los estados fiscales son de cada país.
* **Anulación con pagos aplicados**: primero se desaplica el pago (queda como saldo a favor) y después se anula.

ADR-0024 dejaba la factura sin anulación. Cartera (P23) y los paquetes de país todavía no existen.

## Decisión
1. **Tres tipos nuevos sobre `DocumentEngine`**, en el esquema `sales`:
   * `sales.credit_note`: se crea desde una factura emitida. Cada línea copia la de la factura (precio, descuento, kit,
     tasas de cambio y de referencia) y se vincula a ella con `DocumentLinkKinds.Return`.
   * `sales.debit_note`: ajuste de precio de líneas de la factura o cargos libres. No se vincula: no consume lo pendiente.
   * `sales.return`: recepción en el almacén de lo que dice una nota crédito. Se vincula a sus líneas con `Fulfill`.
   * Todas guardan en `correction_reference` la factura que corrigen y el motivo. Son tablas *parte*: el trigger
     `document_part_guard()` las congela al emitir y tienen RLS.
2. **Lo pendiente sale de los vínculos del motor.** Lo devuelto en total no puede superar lo facturado:
   * Al crear la nota, `sales.credit_note.exceeds_invoiced` trae lo pendiente y lo pedido.
   * Al emitir, el motor lo vuelve a comprobar con la factura bloqueada (`documents.link.exceeds_pending`). Así dos
     borradores no devuelven juntos más de lo facturado.
3. **Misma versión de reglas.** El motor de documentos gana `TaxRulesFromSource(linkKind)`:
   * Un borrador de ese tipo se calcula con la versión de reglas de impuestos de sus documentos de origen, no con la
     vigente.
   * Si el origen no tenía reglas, se calcula sin impuestos.
   * Si los orígenes tienen versiones distintas, falla con `documents.tax_rules_mismatch`.
   * Un emitido sin reglas ya no toma las vigentes al recalcularse.
   * La nota débito es un cobro nuevo: usa las reglas vigentes en su fecha.
4. **Residuo en la última nota.** El paso `CreditResidualStep` va después de los impuestos:
   * Si la nota completa la cantidad de una línea de la factura, le asigna exactamente lo que queda de esa línea: bruto,
     descuento, base e impuestos ya redondeados, menos lo acreditado por las notas anteriores.
   * La suma de las notas da la línea de la factura al centavo.
   * Las parciales se calculan normalmente, con las reglas fijadas.
5. **Disposición por línea** (`return_line`): `restock`, `quarantine`, `scrap` o `none`.
   * Reingreso y cuarentena llevan almacén. El de reingreso, por defecto, es el de salida. El de cuarentena, por defecto,
     sale del parámetro de sucursal `sales.returns.quarantine_warehouse`.
   * Un servicio solo admite `none`.
6. **Costo original.** Inventario expone `FindIssuedAsync(source)`: lo que salió por un documento, con su lote, serie y
   costo unitario.
   * Al emitir la devolución, `ReturnStockEffect` toma esas salidas, menos lo que ya recibieron otras devoluciones, y las
     recibe como `SaleReturn` al costo con que salieron.
   * Deja en `return_cost` lo recibido, o lo dado de merma, con su costo y su valor.
   * La merma no mueve existencias, pero deja su valor.
7. **Anulación** (`POST …/{invoices|credit-notes|debit-notes}/{id}/void`, con motivo y permiso propio `…void`):
   * Un borrador se elimina con `DELETE`.
   * `SalesVoidGuard` decide, en este orden:
     1. una devolución no se anula (`sales.return.not_voidable`);
     2. si `IDocumentVoidPolicy` dice que el estado fiscal ya no lo admite: `sales.invoice.credit_note_required`;
     3. con pagos aplicados: `sales.invoice.has_payments`, con los recibos a desaplicar;
     4. una factura con notas emitidas que la corrigen: `sales.invoice.has_corrections`;
     5. una nota crédito con mercancía recibida: `sales.credit_note.has_returns`.
   * Anular una factura reingresa lo que sacó, al costo original (`ReverseInvoiceStockEffect`).
8. **Política por país.** `IDocumentVoidPolicy` vive en `Erp.Documents`. Ventas registra con `TryAdd` una genérica: se
   puede anular en los estados fiscales del parámetro de empresa `sales.void.allowed_fiscal_states`, que por defecto es
   `none` (nunca transmitido). El paquete de país la reemplaza con `Replace`.
9. **Pagos por contrato.** Ventas consulta `IInvoicePaymentsApi` (`Receivables.Contracts`). Hasta P23, la implementación
   provisional dice que no hay pagos. Desaplicar un pago, que queda como saldo a favor, es tarea de Cartera.

## Consecuencias
* Positivas:
  * Notas y devoluciones reutilizan numeración, inmutabilidad, vínculos y cálculo del motor.
  * El costo de lo devuelto no depende del promedio del día.
  * Cartera y los paquetes de país entran sin tocar Ventas.
* Negativas:
  * Devolver mercancía son dos documentos: la nota crédito y la recepción.
  * Una devolución recibida no se anula: se corrige con un ajuste de inventario.
  * Hasta P23 la guarda de pagos no ve pagos reales.
  * Cada sucursal necesita una serie de numeración por tipo (`sales.credit_note`, `sales.debit_note`, `sales.return`);
    sin ella, crear la nota falla con `organization.numbering.not_configured`.

## Pantallas
* Notas crédito, notas débito y devoluciones tienen lista propia y entrada de menú en Ventas.
* Se crean desde el detalle del documento que corrigen: la factura ofrece «Nota crédito», «Nota débito» y «Anular»; la nota
  crédito con mercancía, «Recibir devolución». El diálogo toma el título de la acción y su botón dice «Emitir»,
  «Recibir» o «Anular»: estos formularios emiten al guardar, no dejan borradores.
* La nota crédito muestra lo que queda por devolver de cada línea y la disposición; la débito, el valor adicional por
  unidad de cada línea y los cargos libres con su categoría de impuesto.
* El detalle de una nota o devolución dice qué factura corrige y el motivo.

## Confirmación
* `tests/Erp.IntegrationTests/Sales/SalesCorrectionsTests.cs` prueba, sobre PostgreSQL:
  * devoluciones parciales acumuladas hasta lo facturado y dos borradores que no se pasan al emitir;
  * la misma versión de reglas tras publicar otra;
  * el residuo en la última nota;
  * el costo original;
  * reingreso, cuarentena y merma por línea;
  * servicios sin mercancía y la nota débito;
  * borrador eliminado, anulación con motivo y reverso de existencias;
  * transmitida → solo nota crédito, y la política configurable;
  * pagos aplicados, notas que corrigen y nota con mercancía recibida;
  * permiso denegado, permiso de anular aparte y aislamiento entre tenants.
* `tests/Erp.UnitTests/Sales/SalesCorrectionsDomainTests.cs` prueba disposición, motivo, residuo, costo y estados
  anulables.
