---
status: propuesto
date: 2026-12-26
---

# ADR-0034: Cobrar la venta de contado al emitirla

## Contexto y problema
Hoy una venta de contado exige dos pasos: emitir la factura y luego registrar el recibo. Entre uno y otro la factura queda debiendo, y si el segundo se
olvida, el efectivo está en el cajón pero no en el turno ([ADR-0033](0033-cajas-y-turnos.md)). ¿Cómo hacerlo en un solo paso sin que ventas conozca los
recibos por dentro?

## Factores de decisión
* La venta y su cobro deben quedar los dos o ninguno.
* Emitir y cobrar son permisos distintos.
* Un cajero que espera no debe frenar a los demás.
* El recibo debe ser igual a cualquier otro.

## Opciones consideradas
* Cartera crea el recibo dentro de la transacción de emisión, por contrato.
* Un evento de "venta emitida" que un worker convierte en recibo.
* La pantalla llama primero a ventas y después a cartera.

## Decisión
Opción elegida: "Cartera crea el recibo dentro de la transacción de emisión, por contrato", porque es la única que no deja ventas emitidas con el cobro a
medias. Un evento podría fallar después de entregar la mercancía (sin turno abierto, sin serie), y dos llamadas pueden quedarse en la primera.

`IDocumentReceiptsApi` (`Receivables.Contracts`) tiene tres tiempos:

| Momento | Qué hace |
|---|---|
| Antes de la transacción | Comprueba el permiso, el cliente, los medios de pago, las tasas, los impuestos sobre el pago y la serie del recibo |
| Dentro, antes del consecutivo de la venta | Toma el turno de caja de quien cobra |
| Dentro, con la partida ya registrada | Numera y escribe el recibo, y lo aplica a la partida |

* **El turno va antes del consecutivo.** Si el turno se está cerrando hay que esperar; hacerlo con la serie de facturas tomada frenaría a todos los
  cajeros de la sucursal.
* **Cartera comprueba el permiso** `receivables.receipt.create` en la sucursal, a diferencia de `IReceivablesLedger`: quien emite no
  siempre puede cobrar.
* **Se cobra todo o nada.** Lo recibido, ya sin el vuelto, debe sumar exactamente lo que se cobra. Un abono parcial se registra después, como siempre.
* **La partida queda en cero.** Con saldo indexado se aplican los dos importes enteros, sin volver a convertir: no quedan centavos.
* **La fecha del recibo es hoy** en la sucursal, aunque el documento lleve otra. Se valora con el tipo de tasa de cartera, como cualquier recibo; si la
  venta usó otra tasa, la diferencia en cambio sale como siempre.
* **El recibo es uno normal**: mismo consecutivo, mismos asientos, mismo turno. Anular la venta exige antes desaplicarlo.

**En la API de ventas.** Crear con `issue`, emitir un borrador y facturar un pedido aceptan `payments` (medio, importe, moneda, tasa pactada y referencia):
* Es opcional: sin `payments` la venta se emite como siempre.
* Solo facturas y tiquetes de contado. Cobrar al emitir una venta a crédito contradiría los vencimientos que lleva impresos; para esas está el recibo.
* Si la venta espera una aprobación queda en borrador y sin cobrar. Aprobarla no la cobra: hay que mandar los pagos al emitirla.
* Si falla, el borrador recién creado se borra, como con cualquier otro error de emisión; uno que ya existía se conserva.
* La respuesta trae `receipt` (id y número). Al consultar la venta después no aparece: el recibo se busca en cartera.
* Repetir la petición con la misma `Idempotency-Key` devuelve el mismo recibo, y dos personas que emiten el mismo borrador a la vez lo cobran una vez.

**En las pantallas.** «Factura rápida» y la nueva «Venta de mostrador» (tiquetes, para el cajero) cobran al emitir:
* «Cobrar ahora» viene marcado para quien puede cobrar. Con el importe en blanco se cobra justo el total en efectivo.
* El vuelto lo calcula la pantalla y no se guarda: el recibo lleva lo que se queda en la caja. Solo sale del efectivo en la moneda de la venta.
* Lo que vale un pago en divisas lo dice `GET /receivables/receipts/conversion`, con la misma tasa y el mismo redondeo que el recibo. De una divisa se
  indica solo lo que se cobra: dar vuelto en otra moneda descuadraría el arqueo de las dos, y queda por resolver.
* `GET /sales/products/lookup` admite también a quien solo emite tiquetes.
* «Tiquetes de mostrador» los lista; ahí se emiten los que esperaban una aprobación.

**Lo que quedó pendiente** se cobra con «Cobrar», en la lista y en el detalle de facturas, tiquetes y notas débito con saldo. Abre el recibo normal con el
cliente, la factura marcada y su saldo, y todo se puede cambiar:
* La lista pregunta a cartera una vez por página: `GET /receivables/receivable/items?documentId=…&documentId=…`. Ventas no guarda si está cobrada.
* Un saldo indexado se propone en la moneda de la factura, a lo que vale hoy.
* Si mientras tanto otra persona la cobró, el recibo no se registra hasta que el usuario decida: el dinero quedaría como anticipo sin avisar.

**Por etapas**
1. Cartera puede crear el recibo en la transacción de otro módulo (hecho).
2. La API de ventas acepta el cobro al emitir facturas y tiquetes (hecho).
3. Cobro y vuelto en «Factura rápida», y pantalla de venta de mostrador (hecho).
4. Botón «Cobrar» en las facturas pendientes (hecho).

## Consecuencias
* Positivas: una venta de contado nunca queda debiendo por descuido; el arqueo cuadra con lo vendido; no hay cambios en la base de datos.
* Negativas: la emisión hace más trabajo dentro de su transacción y toma también el consecutivo de recibos.
* Si falla el cobro, no se emite la venta: el cajero corrige y vuelve a intentar.

## Confirmación
* Integración (`DocumentReceiptsTests`): venta saldada, reversión sin gastar consecutivos, importe distinto, permiso y alcance denegados, pago en divisa,
  saldo indexado, turno obligatorio, aislamiento entre tenants, cierre simultáneo y varios cajeros a la vez.
* Integración (`SalesCollectionTests`): cajero que emite y cobra un tiquete, borrador y pedido, permiso y alcance, importe distinto, tipos y condiciones que
  no se cobran, aprobación pendiente, turno obligatorio, doble clic, emisión simultánea y aislamiento entre tenants.
* Pantallas (`collection.test.ts`, `counter.test.tsx`): reparto y vuelto, teclado, divisas, cobro fallido, sin turno, sin permiso y borradores.
* Cobro posterior: `SalesCollectionTests` (deuda por documento, permiso, alcance y tenants), `corrections.test.tsx` y `receivables.test.tsx`.
* Los recibos normales usan el mismo código: los siguen cubriendo `ReceivablesApiTests` y `CashClosingApiTests`.
