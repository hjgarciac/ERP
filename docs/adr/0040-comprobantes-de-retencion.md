---
status: propuesto
date: 2026-12-31
---

# ADR-0040: Comprobantes de retención emitidos y recibidos

## Contexto y problema
En algunos países, quien retiene un impuesto debe entregar un comprobante: uno por proveedor y retención, con consecutivo propio, que puede reunir varias
facturas. Y lo que un cliente retiene a la empresa solo se descuenta de su deuda cuando entrega el suyo.

El sistema ya calcula las retenciones al comprar y las descuenta de lo que se debe, pero no tiene ese documento. Tampoco puede escribir números con el periodo y ceros
a la izquierda, ni guardar el número de control que traen las facturas de esos proveedores. ¿Cómo se agrega sin que lo vea quien no lo usa?

## Factores de decisión
* Lo emitido es inmutable, con consecutivo sin huecos y PDF.
* Un documento no puede quedar en dos comprobantes vigentes, aunque dos personas lo certifiquen a la vez.
* Lo retenido no se puede descontar dos veces.
* Una empresa de un país que no los usa no debe notar nada.

## Opciones consideradas
Para el emitido:
* Un tipo de documento más del motor de documentos, con tablas propias para su detalle.
* Una tabla aparte, con su numeración, su PDF y su anulación.

Para el recibido:
* Un abono en la cartera, registrado como tal.
* Un medio de pago «retención» dentro del recibo de caja.

Para saber qué empresas los usan:
* Una marca en la retención, dentro de los datos del paquete del país.
* Un parámetro que enciende cada empresa.

## Decisión
**Emitido: un documento del motor** (`purchasing.withholding_certificate`). De ahí salen el consecutivo, el PDF, la anulación con motivo y la inmutabilidad. Una tabla aparte
obligaría a repetir todo eso.
* Se crea ya emitido: no tiene borrador. Sus importes van en la moneda de la empresa y se copian de lo que se calculó en cada factura, sin volver a aplicar reglas.
* Reúne facturas, documentos soporte y notas crédito, que restan, de un proveedor, una sucursal y una retención. El total debe ser positivo.
* **No mueve cartera**: lo retenido ya se descontó al registrar la factura.
* Al emitir se bloquean los documentos de origen, siempre en el mismo orden, y se comprueba que no estén en otro comprobante vigente.
* Un documento certificado no se puede anular sin anular antes su comprobante. Al anularlo, sus documentos se pueden certificar de nuevo, con otro número.

**Recibido: un abono en la cartera** (`receivables.withholding_received`). No entra dinero, así que no es un medio de pago: pasarlo por el recibo de caja descuadraría los
turnos.
* Crea una partida a favor y la aplica a las facturas que se indiquen, todo en la misma transacción. Anularlo la desaplica y las facturas vuelven a deberse.
* El número no se repite entre los vigentes de un cliente y una retención. Lo garantiza un índice único, no una consulta previa.
* En contabilidad tiene su propia categoría, `withholding_received.{impuesto}`.
* Donde se usan, el paquete no debe calcular esa retención al vender: se descontaría dos veces.

**Quién los usa: una marca `certificate` en `taxes.json`.** Lo decide la norma del país, no el usuario. Sin ella, las pantallas no salen en el menú, el tipo de documento
no se ofrece en la numeración, las facturas no piden número de control y la Api rechaza el registro.

**Número con formato**: la serie admite un periodo (año, o año y mes) entre el prefijo y el consecutivo, y una cantidad de cifras. Sin ellos se escribe como siempre.
El periodo es solo texto: el consecutivo **no** vuelve a empezar.

**Número de control**: un campo de texto opcional junto al número de la factura del proveedor.

**Trozos de plantilla**: una plantilla puede usar los trozos de versiones anteriores de su paquete; si hay varios, el más nuevo. Así una versión nueva no copia los que
no cambian.

## Consecuencias
* Positivas:
  * Otro país que los pida solo agrega la marca, su plantilla y sus textos.
  * Quien no los usa no ve cambios: ni pantallas, ni campos, ni números distintos.
* Negativas:
  * No se emiten solos: alguien elige qué documentos van en cada uno. Si la norma fija un plazo, hoy nadie avisa.
  * El consecutivo no puede reiniciarse cada mes o cada año. Para eso haría falta una serie por periodo.
  * Una factura con un comprobante recibido no se puede anular hasta anular el comprobante.
  * Un documento que se certificó mal por su importe se corrige con una nota y un comprobante nuevo, no editándolo.

## Confirmación
* `VenezuelanCertificateTests` (conformidad): emisión, impresión, anulación, notas, moneda extranjera, permisos, aislamiento entre tenants y concurrencia, en los dos
  sentidos. También, que un tenant de otro país no los encuentre ni pueda registrarlos.
* `NumberingSeriesTests` y `FiscalSeedsTests`: el formato del número, la marca y los trozos de plantilla.
* Los casos dorados y las pruebas de los países existentes no cambian.
