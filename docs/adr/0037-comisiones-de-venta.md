---
status: propuesto
date: 2026-12-28
---

# ADR-0037: Comisiones de venta como un libro de movimientos

## Contexto y problema
La empresa paga a sus vendedores un porcentaje de lo que venden: uno igual para todos o uno propio de cada quien. La comisión se gana al facturar, y las
devoluciones y anulaciones deben restarla. Los porcentajes cambian y las facturas no. ¿Dónde se guarda la comisión para que siempre se pueda explicar?

## Factores de decisión
* Un cambio de porcentaje no puede alterar la comisión de ventas ya hechas.
* Lo que ya se pagó de un mes no puede cambiar porque una venta se anule después.
* El vendedor no puede ver ninguna comisión, ni siquiera la suya.
* El documento emitido es inmutable (ADR-0022).

## Opciones consideradas
* Calcularla en el reporte, con el porcentaje de la fecha de cada documento.
* Guardar el porcentaje y el valor en el documento de venta.
* Un libro de movimientos aparte, escrito al emitir y al anular.

## Decisión
Opción elegida: "Un libro de movimientos aparte, escrito al emitir y al anular". Calcularla en el reporte cambiaría los meses ya pagados con cada anulación.
Guardarla en el documento la mostraría a quien puede leer la factura, que es justo quien no debe verla.

**Porcentajes** (`sales.commission_rate`)
* Hay uno general por empresa y, si se quiere, uno propio por vendedor. El propio reemplaza al general; con 0 % no comisiona. No hay un modo que elegir: quien
  quiere uno solo para todos no registra propios.
* Tienen vigencia y no se cruzan. Solo empiezan o terminan de hoy en adelante; el que está mal se anula y se registra otro.

**Movimientos** (`sales.commission_entry`, solo inserción, en la misma transacción que emite o anula)

| Hecho | Efecto |
|---|---|
| Factura o documento de punto de venta | Suma |
| Nota débito | Suma |
| Nota crédito | Resta |
| Anular uno de los anteriores | Compensa exactamente lo que dejó |
| Recibir la mercancía devuelta, cotizar, pedir | Nada |

* La base es el valor neto, después de descuentos y antes de impuestos, en la moneda de la empresa. Se guarda con 4 decimales.
* El porcentaje es el de la fecha del documento y queda en el movimiento. Las notas usan el vendedor y el porcentaje de su factura. Si la factura no dio
  comisión, sus notas tampoco la restan.
* Cada resta cuenta el día en que ocurre: anular en febrero una venta de enero baja febrero. Un vendedor puede quedar en contra.

**Quién la ve**
* `sales.commission.read` y `sales.commission.manage` son para los porcentajes; `reports.commission.read`, para el reporte y sus exportaciones. El
  administrador tiene todos, y el contador y el rol de solo lectura los de consulta. El rol Vendedor no tiene ninguno.
* Las respuestas de ventas y de terceros no llevan ningún dato de comisión.

## Consecuencias
* Positivas:
  * Cada peso del reporte lleva a un documento, con el porcentaje que se usó.
  * El reporte suma movimientos: no depende de los resúmenes diarios ni se retrasa.
* Negativas:
  * Las ventas emitidas antes de registrar un porcentaje no tienen comisión, y no se recalculan.
  * El reporte de comisiones y el de ventas pueden no coincidir en un mes: las anulaciones caen en fechas distintas.
  * Varias notas parciales de una factura pueden dejar una diferencia de 0,0001 por redondeo.
* Pendiente:
  * Liquidar periodos y registrar el pago. Su tratamiento laboral depende del país: `// TODO-LEGAL`.
  * Que el vendedor vea la suya. Necesita un permiso propio y enlazar el usuario con su tercero; no basta con darle los de hoy.

## Confirmación
* `SalesCommissionTests`: cada fila de la tabla, la vigencia, la moneda, dos cambios a la vez, el aislamiento entre tenants, y que el rol Vendedor no
  encuentre comisiones en ninguna respuesta.
* `RoleEndpointsTests` fija la lista exacta de permisos del rol Vendedor.
* `ReportPerformanceTests` incluye los dos reportes.
