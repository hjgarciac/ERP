---
status: propuesto
date: 2027-01-01
---

# ADR-0042: Número de control que asigna un proveedor autorizado

## Contexto y problema
La transmisión (ADR-0030) supone que el documento sale completo de aquí y que el organismo lo valida. Hay países donde la empresa pone el consecutivo y una
imprenta digital autorizada le asigna **después** un segundo número, el de control. Sin él, el documento no vale como factura.

Ese número y los datos de la imprenta van impresos, en los libros y en las notas que corrigen la factura. La norma también pide datos que las plantillas no
recibían: hora de emisión, domicilios, código del producto e importe de lo que se corrige.

¿Cómo se agrega sin cambiar lo que ya transmiten e imprimen los países existentes?

## Factores de decisión
* Los países existentes envían, imprimen y consultan exactamente lo mismo, y no leen nada de más.
* El núcleo no conoce imprentas ni sabe qué datos exige cada norma.
* No se debe escribir la integración de una imprenta real antes de que la empresa elija una.

## Opciones consideradas
Para el número de control:
* Guardarlo como el código único que ya existe.
* Un campo propio y opcional en lo que devuelve el proveedor.
* Un campo de país en el documento (`ext`).

Para los datos de la imprenta:
* Un campo por dato en el núcleo.
* Un conjunto de textos con las claves que elija el paquete.

Para lo que falta imprimir:
* Dárselo siempre a todas las plantillas.
* Que el paquete lo pida en `print-fields.json`.

## Decisión
**Un campo propio.** `FiscalReceipt.ControlNumber` se guarda en la transmisión (`fiscal_submission.control_number`). El código único es otra cosa y los dos pueden
existir a la vez. Un documento emitido no cambia, así que tampoco cabe en su `ext`.

**Un conjunto de textos para la imprenta.** `FiscalReceipt.Details` se guarda como JSON y la plantilla lo lee en `fiscal.details`. Nunca lleva credenciales.

**Lo que se imprime, a pedido.** `print-fields.json` admite tres fuentes nuevas: `partyContact` (dirección o correo del tercero), `issueTime` (hora en la zona de la
sucursal) y `productCode`. Un adaptador declara `UsesDetails` para recibir esos mismos datos y el importe de lo que corrige. Por defecto, nada de eso se lee.

**El domicilio fiscal es un atributo de la empresa**, con fechas como los demás: lo declara el paquete y es obligatorio solo donde lo pida.

En el paquete `ve` (0.5.0):
* Estados de la factura y las notas: emitida, con número de control, entregada, rechazada y en contingencia.
* Se anula mientras no tenga número de control; después se corrige con una nota. Si no se sabe si la imprenta la recibió, no se puede anular.
* El adaptador arma un contenido neutro. Cada imprenta real será una clase `IDigitalPrinter` que lo traduce a su formato.
* Hoy solo hay imprentas simuladas, para tenants de prueba:
  * `ve_simulated` contesta sin red y siempre igual. No guarda nada: sus números salen del documento y **no son consecutivos**. Con ella corre la suite.
  * `ve_printer_simulator` llama a `tools/Erp.DigitalPrinterSimulator`, un programa aparte que se porta como una imprenta real: pide clave, exige cada
    serie en orden, tarda en asignar, da números consecutivos y rechaza lo que no cuadra. Solo se ofrece si la instalación configura su dirección; una
    empresa no puede cambiarla.

**Los que llegan antes de tiempo esperan.** `FiscalOutcome.Postponed` dice que el proveedor no recibió el documento porque falta uno anterior. Se reintenta con
la misma espera creciente de siempre, se puede anular y no cuenta como caída, así que no lleva a contingencia.

## Consecuencias
* Positivas:
  * Integrar una imprenta real es una clase y sus textos, sin tocar el núcleo.
  * No hay pantallas, endpoints ni permisos nuevos: la conexión, el seguimiento y la entrega son los que ya existen.
* Negativas:
  * La dirección y el correo del tercero se imprimen como estén al generar el PDF, no como estaban al emitir. El PDF que se entrega queda guardado.
  * El ERP no envía en orden: reintenta hasta que al documento le toca. Con muchas facturas seguidas, las últimas pueden tardar varios minutos.
  * Con una imprenta que exige orden, anular una factura sin número de control deja un hueco que **detiene su serie**. En el simulador se salta desde su
    página; con una real hay que preguntarle cómo se informa.
  * En contingencia, el documento solo espera. El talonario en papel que admite la norma no se registra en el sistema.
  * Las guías de despacho y los comprobantes de retención no pasan por la imprenta.

## Confirmación
* `SimulatedDigitalPrinterTests` (unitarias): respuestas, contenido enviado en bolívares y en divisa, exentos, contribuyente formal y anulación.
* `VenezuelanDigitalInvoiceTests` (conformidad): desde la emisión por la Api hasta el PDF, el correo y el libro de ventas.
* `PrinterBookTests` (unitarias) y `VenezuelanPrinterSimulatorTests` (conformidad, por red): orden, demora, respuesta perdida, caída, clave equivocada y notas.
* `ColombianTransmissionTests`, `FiscalDeliveryTests` y los casos dorados de los países existentes pasan sin cambios.
