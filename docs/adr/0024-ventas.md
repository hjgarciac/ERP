# ADR-0024: Ventas sobre el motor de documentos

Estado: propuesto (P19).

## Contexto
El módulo de ventas necesita cotizaciones, pedidos y facturas con:
* descuentos limitados por rol (P08) y condiciones de pago;
* lista de precios automática y kits;
* control del cupo de crédito del cliente, que vive en Cartera, todavía sin implementar (P23);
* un escenario bimonetario: precio en moneda de referencia y documento en moneda legal.

Todo debe respetar la base común de documentos (ADR-0022): inmutabilidad, numeración al emitir y efectos dentro de la
transacción de emisión.

## Decisión
1. **Tres tipos sobre `DocumentEngine`**: `sales.quote`, `sales.order` y `sales.invoice`, en el esquema `sales`.
   * Lo propio de ventas va en tablas *parte* del documento: condiciones, cuotas, detalle de línea, componentes de kit,
     reservas del pedido y aprobaciones.
   * El trigger `document_part_guard()` las congela al emitir, igual que las líneas.
   * El pedido añade el estado `cancelled` (anulado a efectos del motor), con motivo obligatorio. La anulación de la
     factura y las notas que la corrigen se definen en ADR-0025.
2. **Relaciones entre documentos con los vínculos del motor**:
   * cotización → pedido usa `Convert`; pedido → factura usa `Invoice`, total o parcial.
   * El pendiente se calcula siempre desde los vínculos (`GetPendingAsync`), nunca con un campo acumulado.
   * Un documento creado desde otro no permite cambiar sus líneas.
3. **Reservas**:
   * El pedido reserva existencias al emitirse, con vencimiento en `sales.orders.reservation_days` (sucursal).
   * La factura que viene del pedido sale contra esa reserva.
   * Cancelar el pedido libera sus reservas con un efecto de transición.
   * El vencimiento lo procesa el trabajo de vencimiento de reservas de Inventario.
4. **Límites y aprobaciones**:
   * El descuento efectivo combina el de línea y el global, redondeado hacia arriba a 4 decimales.
   * Se compara con el límite `discount.max_percent` del rol en la sucursal.
   * Si lo supera, la emisión falla con `sales.discount.approval_required`: el borrador queda guardado y el error trae su id.
   * Para el crédito, el parámetro `sales.credit.on_exceeded` decide si se bloquea o si se pide aprobación.
   * La aprobación la da otra persona con `sales.{discount|credit}.approve` y dentro de su propio límite. Rige la segregación
     de funciones de ADR-0011.
   * El valor a aprobar lo calcula el servidor, nunca el cliente.
5. **Crédito a través de `Receivables.Contracts`**:
   * Ventas solo conoce `ICustomerCreditApi`.
   * Hasta P23, la implementación provisional (`PartiesCustomerCredit`) toma el cupo del rol de cliente en Terceros.
   * Se registra con `TryAdd`, así que Cartera la reemplaza sin tocar Ventas.
6. **Bimonetario**:
   * La moneda de referencia sale del parámetro de la sucursal y se puede indicar en el documento.
   * El precio se resuelve en esa moneda y se convierte a la del documento con la tasa vigente.
   * `sales.bimonetary.rate_fixing` decide si la tasa se fija al emitir (por defecto) o al crear el borrador.
   * Al fijarla se recalcula. El documento guarda la tasa, su id, el total en moneda legal y el total en referencia.
7. **Kits**:
   * Al facturar, salen los componentes.
   * El precio del kit se reparte entre ellos para los impuestos con `ITaxLineSplitter`.
   * El reparto es por precio de lista (por defecto) o por cantidad, según `sales.kits.price_allocation`.
   * Las proporciones se redondean a 10 decimales y el residuo va al componente de mayor peso.
8. **Pantalla de factura rápida**:
   * Todo es por teclado: F2, Enter, + y −, Supr, Ctrl+Enter.
   * Los totales vienen de `POST …/calculate`, que calcula sin guardar.
   * La emisión usa `Idempotency-Key`, así que un doble envío devuelve la misma factura.
9. **Vendedor del documento** (el tercero al que se le atribuye la venta, no el usuario que la registra):
   * Si no se indica, la Api toma el asignado al cliente. Si ese ya no es un vendedor activo de la empresa, queda sin vendedor.
   * Se puede indicar otro, o `withoutSalesperson` para dejarlo sin ninguno.
   * El pedido, la factura y las notas creados desde otro documento conservan el suyo.

## Consecuencias
* Positivas:
  * Ventas no tiene numeración, inmutabilidad ni cálculo propios: los hereda del motor.
  * Cartera podrá entrar sin cambios en Ventas.
  * Las aprobaciones dejan rastro por documento.
* Negativas:
  * Emitir con descuento excesivo deja un borrador a la espera de aprobación.
  * El total en moneda de referencia de un borrador es estimado: solo es definitivo al emitir.

## Confirmación
* Pruebas de integración en `tests/Erp.IntegrationTests/Sales`:
  * saldo pendiente tras facturar parcialmente;
  * aprobación de descuento por otra persona;
  * tasa y ambos totales en la factura bimonetaria;
  * misma Idempotency-Key sin duplicar;
  * permiso denegado, alcance de sucursal y aislamiento entre tenants.
* Las pruebas de arquitectura verifican capas y dependencias.
