---
status: propuesto
date: 2027-01-01
---

# ADR-0041: Libros, archivos para el organismo y calendario con dígito de verificación

## Contexto y problema
Un paquete de país ya puede traer reportes legales: el núcleo lee los documentos del periodo y el paquete arma el archivo. Para un libro de compras o un archivo de
retenciones eso no alcanza: una compra solo llega con nuestro número interno, una nota no dice qué documento corrige y los comprobantes de retención no llegan.

Además, el calendario busca el vencimiento por la última cifra de la identificación **sin** el dígito de verificación, y hay países donde la cifra que cuenta es ese dígito.

¿Cómo se amplía sin cambiar lo que ya reciben los países existentes?

## Factores de decisión
* Los reportes y vencimientos de los países existentes dan exactamente lo mismo, y no leen nada de más.
* El paquete no conoce los módulos, y ningún módulo lee las tablas de otro.
* Mejor no dar archivo que dar uno que el organismo devuelve o que declara mal sin avisar.

## Opciones consideradas
Para los datos que faltan:
* Agregarlos a `FiscalDocument`, y que cada módulo los llene siempre.
* Leerlos aparte y solo cuando un reporte los pide.
* Que el paquete consulte a los módulos.

Para los archivos:
* Ampliar los reportes en columnas que se describen con datos.
* Una clase por archivo en el paquete.

Para el calendario:
* Una marca en cada vencimiento.
* Un `IFiscalCalendar` propio del paquete.

## Decisión
**Los datos se leen aparte y a pedido.** Un reporte declara `UsesDetails` o `UsesCertificates`; por defecto, no. Cada módulo responde por sus documentos con
`IFiscalDocumentDetailSource` (número, control y fecha del documento del tercero, y el documento que se corrige) e `IFiscalCertificateSource` (comprobantes vigentes, emitidos
y recibidos). Llenarlos siempre haría más lentos todos los reportes, también los de quien no los usa.

**Una clase por archivo.** Reparten un documento en varias líneas, lo resumen por día o escriben XML: no caben en columnas descritas con datos. Lo común, escribir
texto separado y protegerlo de fórmulas, queda en `DelimitedText`, que ya usan los reportes en columnas.

**Un archivo se genera completo o no se genera.** Si un dato no tiene código oficial, falta la identificación de la empresa, las fechas abarcan dos periodos o no hay qué
informar, hay un error que dice qué corregir.

**Calendario: una marca `includesCheckDigit` en cada vencimiento.** Si la empresa no tiene el dígito, se avisa la fecha más temprana.

En el paquete `ve` (0.4.0):
* Libros de compras y de ventas, con detalle y resumen. Una retención va en el periodo de su comprobante: junto a su documento si es del mismo, o en un renglón propio.
* El archivo de retenciones de IVA sale de los comprobantes emitidos en la quincena; el de ISLR, de las compras del mes con concepto de retención, también las que no
  tuvieron retención.
* Las retenciones de los libros se leen de los comprobantes, no de lo calculado en la factura: lo que no se ha certificado no se ha declarado.

## Consecuencias
* Positivas:
  * Otro país con archivos propios solo agrega su clase y sus textos.
  * No hay tablas, endpoints, permisos ni pantallas nuevas: los reportes salen en la pantalla que ya existe.
* Negativas:
  * Un comprobante emitido después de presentar el archivo cambia el archivo de ese periodo. No se guarda cuál se presentó.
  * El calendario se carga cada año, cuando el organismo lo publica. De un periodo sin cargar nadie avisa.
  * Una nota de crédito de un mes anterior no entra en el archivo de ISLR: hay que declararla aparte.
  * Un proveedor sin código oficial detiene el archivo entero hasta corregirlo.

## Confirmación
* `VenezuelaComplianceTests` (unitarias): columnas, redondeo, reparto, errores y vencimientos.
* `VenezuelanComplianceTests` (conformidad): los mismos archivos con documentos emitidos por la Api, permisos y aislamiento entre tenants.
* Las pruebas de los países existentes no cambian.
