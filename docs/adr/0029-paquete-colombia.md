# ADR-0029: Paquete de Colombia y lo que exigió del núcleo

Estado: propuesto. Usa el mecanismo del [ADR-0028](0028-mecanismo-de-paquetes-de-localizacion.md).

## Contexto
El primer paquete real necesita retenciones con base mínima por concepto, una retención calculada sobre otro impuesto, impuestos por municipio y
actividad, y datos fiscales que cambian con el tiempo. El motor de impuestos solo conocía un régimen por tercero y otro por empresa, y una categoría
por producto. Nada de esto es exclusivo de un país.

## Decisión
1. **El núcleo aprende conceptos, no normas.** El motor de impuestos recibe más datos neutros: régimen de renta, clase de contribuyente, agente de
   retención, autorretenedor y actividad, de la empresa y del tercero; municipio de la sucursal y concepto de retención de la línea. El paquete
   dice qué atributo alimenta cada uno (`taxInput`).
2. **Primero los impuestos, después las retenciones.** Una regla de retención puede exigir un mínimo sobre lo acumulado de su concepto en el
   documento (`withholding.base_amount`) y calcularse sobre un impuesto ya calculado (`tax.base_tax`).
3. **El concepto de retención va aparte de la categoría fiscal del producto**: un mismo bien puede estar excluido de un impuesto y sujeto a una
   retención.
4. **Los datos fiscales de la empresa llevan fechas** en `ext`: un texto si no cambia, o una lista de `{ value, from, to }`. Se usa el que rige en la
   fecha fiscal del documento. Los del tercero ya las tenían.
5. **Documento soporte y tiquete de punto de venta son tipos propios** de compras y ventas, con sus permisos y su numeración, y comparten el flujo
   de la factura.
6. **Emitido no es validado.** El paquete declara los estados fiscales emitido, validado, rechazado y entregado. Hasta que exista la transmisión
   real, su adaptador solo responde en el ambiente simulado; en los demás devuelve `localization.co.transmission_not_available`.
7. **Un valor que falta detiene el cálculo.** La UVT tiene fecha final: sin la del año siguiente, la retención falla en vez de usar una vencida.
8. **Versión 0.x hasta que lo valide un contador.** Los valores están marcados `TODO-LEGAL` y listados en
   [CO-pendientes](../localization/CO-pendientes.md).
9. **Un atributo fiscal puede admitir varios valores a la vez** (`multiple`), como las responsabilidades del RUT: dos periodos solo chocan si son del
   mismo valor. No puede alimentar una regla de impuestos, que espera uno solo. Responsabilidades y municipio se eligen de una lista del paquete.
10. La suite de conformidad exige perfil y casos dorados a **todo** paquete con reglas.

## Consecuencias
* Positivas:
  * Una tarifa, una base mínima o un municipio nuevo son datos, no código.
  * Se resuelve el límite de «un solo régimen» que anotó el ADR-0028.
* Negativas:
  * Subir de 0.1.0 a 0.2.0 exige completar tres datos de la empresa antes de activar la versión.
  * Una regla por municipio y actividad: con muchos municipios el conjunto crece y puede necesitar tablas de tarifas en el motor.
  * Un municipio sin regla no retiene y no avisa.
  * El municipio de la sucursal no tiene fechas y no se valida contra un catálogo.
  * Una sola actividad económica por empresa y por tercero.
  * Documento soporte y tiquete de punto de venta tienen API y permisos, pero todavía no pantalla.

## Confirmación
* Conformidad: 22 casos dorados del paquete, con el mismo negocio antes, durante y después de una suspensión de bases mínimas.
* Integración (`ColombiaPackageTests`): la empresa no activa el paquete sin sus datos, y el simulador muestra la diferencia entre dos vigencias.
* Unitarias: periodos de retención sin huecos ni cruces, exento frente a excluido, estados y anulación.
