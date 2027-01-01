# Venezuela: qué debe validar el contador

Paquete `ve` 0.5.0, en vista previa: solo lo activan los tenants de prueba. **Ningún valor de esta lista está validado.** Los documentos se imprimen
con la leyenda «Documento de prueba, sin validez fiscal». Lo que falta construir está en el [plan](VE-plan.md).

Origen de cada valor:

* **Investigación**: sale de las fuentes del plan (firmas, prensa y blogs). Falta confirmarlo con la Gaceta Oficial.
* **Ejemplo**: no se encontró fuente. Se puso un valor para poder probar; **no tiene respaldo**.

Los datos están en `src/Localization/Erp.Localization.VE/Seeds/`: las secciones 1 a 3 en `0.1.0/`, las 4 a 7 en `0.2.0/`, la 8 en `0.3.0/`, las 10 a 12 en `0.4.0/` y la 14 en `0.5.0/`. Los libros y archivos de las secciones 9 y
10 son código, en `Fiscal/`. Todas las vigencias empiezan el 2026-01-01 porque desde ahí se cargaron, no
porque la norma empiece ese día: un documento con fecha anterior no calcula IVA ni retenciones.

Los casos de `Golden/` traen el resultado esperado de cada valor, calculado a mano. Son lo más fácil de revisar: un archivo por situación.

## 1. IVA

| ✓ | Dato | Valor cargado | Origen | Archivo |
|---|------|---------------|--------|---------|
| ☐ | Alícuota general | 16 % | Investigación | `taxes.json`, `rules.json` |
| ☐ | Alícuota reducida | 8 % | Investigación | `taxes.json`, `rules.json` |
| ☐ | Adicional a bienes suntuarios | 15 %, sobre la misma base y además de la general | Investigación; la base es ejemplo | `taxes.json`, `rules.json` |
| ☐ | Exportación | 0 %, y se informa la base | Ejemplo | `taxes.json`, `rules.json` |
| ☐ | Exento y no sujeto | No llevan renglón de IVA | Ejemplo | `product-tax-categories.json` |
| ☐ | Contribuyente formal | No cobra IVA, ni en ventas ni como proveedor | Ejemplo | `rules.json` |
| ☐ | Nota de crédito o débito tras un cambio de alícuota | Usa la alícuota de la fecha de la nota | Ejemplo | `rules.json` |

## 2. Identificación

| ✓ | Dato | Valor cargado | Origen |
|---|------|---------------|--------|
| ☐ | Dígito del RIF | Módulo 11, pesos 3-2-7-6-5-4-3-2, letra por 4 (V=1, E=2, J=3, P=4, G=5); 10 y 11 dan 0 | Ejemplo: coincide con 8 RIF de instituciones conocidas |
| ☐ | Letra C del RIF | Se acepta con el dígito escrito y **no se comprueba** | Se desconoce su valor |
| ☐ | Cédula | V o E y de 1 a 8 dígitos | Ejemplo |
| ☐ | Pasaporte | Letras y números, sin longitud fija | Ejemplo |
| ☐ | Siglas `RIF`, `CI` y `PAS` | Código legal de cada tipo | Ejemplo |

## 3. Documentos e impresión

| ✓ | Dato | Valor cargado | Origen |
|---|------|---------------|--------|
| ☐ | Códigos de tipo | 01 factura, 02 nota de débito, 03 nota de crédito | Ejemplo |
| ☐ | Anulación | Se puede anular mientras no tenga número de control; después, solo con una nota de crédito | Ejemplo |
| ☐ | Textos de la factura y las notas | Condición ante el IVA y clase de contribuyente | Ejemplo |

Lo que agrega la factura digital está en la sección 14.

## 4. Retención de IVA (al comprar)

| ✓ | Dato | Valor cargado | Origen | Casos |
|---|------|---------------|--------|-------|
| ☐ | Quién retiene | La empresa cuya clase de contribuyente es especial | Investigación | 10, 23 |
| ☐ | Porcentaje general | 75 % del IVA. También si el proveedor no tiene el dato | Investigación; lo segundo es ejemplo | 10 |
| ☐ | Porcentaje total | 100 %, si el proveedor está marcado así a mano | Investigación | 11 |
| ☐ | Alícuota adicional | Se retiene igual que la general, y se suman | Ejemplo | 11, 13 |
| ☐ | Exclusiones | El proveedor marcado «No se le retiene». Lo exento y lo no sujeto no llevan IVA que retener | Investigación | 12, 13 |
| ☐ | Cuándo | Se calcula en la orden, la recepción y la factura. La norma dice al pago o abono en cuenta, lo primero | Ejemplo | 20 |
| ☐ | Nota de crédito del proveedor | Devuelve las retenciones, con los datos de la fecha de la nota | Ejemplo | 21 |

No se decide solo, hay que marcarlo en el proveedor: factura sin requisitos o con el IVA sin discriminar, proveedor marcado en el portal, caja chica hasta 20 UT
y servicios públicos domiciliados.

## 5. Retención de ISLR y unidad tributaria (al comprar)

| ✓ | Concepto | Natural residente | Jurídica domiciliada | Origen | Casos |
|---|----------|-------------------|----------------------|--------|-------|
| ☐ | Honorarios | 3 % | 5 % | Investigación | 14, 15 |
| ☐ | Comisiones | 3 % | 5 % | Investigación | 14, 15 |
| ☐ | Arrendamiento de inmuebles | 3 % | 5 % | Investigación | 14, 15 |
| ☐ | Publicidad | 3 % | 5 %, sin distinguir la radio, que sería 3 % | Investigación | 14, 15 |
| ☐ | Servicios | 1 % | 2 % | Investigación | 14, 15 |
| ☐ | Fletes | 1 % | 3 % | Investigación | 14, 15 |

| ✓ | Dato | Valor cargado | Origen | Casos |
|---|------|---------------|--------|-------|
| ☐ | Quién retiene | La empresa que se declara agente de retención de ISLR. El dato es obligatorio | Investigación | 23 |
| ☐ | Base | El precio sin IVA | Investigación | 20 |
| ☐ | Sustraendo del natural residente | UT × tarifa × 83,3334, una vez por concepto y documento. Hasta 83,3334 UT no se retiene | Investigación; «por documento» es ejemplo | 14, 16, 17 |
| ☐ | UT hasta el 2026-12-30 | Bs 43 | Investigación | 18 |
| ☐ | UT desde el 2026-12-31 | Un euro a la tasa oficial **de la fecha del documento**, hasta el 2028-12-31 | La regla es investigación; el día es ejemplo | 19 |
| ☐ | No residentes | **No se les retiene**: las fuentes no coinciden en tarifa ni base | Sin cargar | 22 |

* Si al producto le falta el concepto, o al proveedor el tipo de persona, no se retiene ISLR y **el sistema no avisa**.
* Desde el 2026-12-31, comprar a un natural residente exige tener registrada la tasa del euro.
* Lo que un cliente especial nos retiene no se calcula al vender (caso 24). Se registra cuando entrega su comprobante (sección 8).

## 6. IGTF (al cobrar)

| ✓ | Dato | Valor cargado | Origen |
|---|------|---------------|--------|
| ☐ | Tarifa | 3 % | Investigación |
| ☐ | Quién lo cobra | La empresa cuya clase de contribuyente es especial | Investigación |
| ☐ | Base | Lo recibido en otra moneda, IVA incluido; lo recibido en bolívares no lleva | Investigación |
| ☐ | Efectivo | Lleva | Investigación |
| ☐ | Transferencia y «otro» | Llevan. Se supone que vienen de fuera de la banca nacional: el sistema no sabe de qué banco salen | Ejemplo |
| ☐ | Tarjeta y cheque | No llevan | Ejemplo |

Se calcula en el recibo de caja, por cada medio de pago. Lo comprueba `VenezuelanPaymentTests`; los casos de `Golden/` solo cubren documentos. La factura
no lo muestra.

## 7. Tasa de cambio

| ✓ | Dato | Valor cargado | Origen |
|---|------|---------------|--------|
| ☐ | Fuente | Página del Banco Central de Venezuela, dólar y euro | Ejemplo: falta confirmar que es la que se debe usar |
| ☐ | Día en que rige | El de la «fecha valor» que muestra la página | Ejemplo |
| ☐ | Fines de semana y feriados | La última tasa anterior | Ejemplo |

* La fuente lee el HTML: no se encontró un servicio de datos. Si la página cambia, no guarda nada, lo anota en el log y la tasa se carga a mano.
* La página solo muestra la última tasa. Si el worker está apagado un día, esa tasa no se recupera y se carga a mano.
* Hay que elegirla en Monedas, en el tipo de tasa oficial. Solo se consulta si algún tenant la eligió. La dirección se cambia en
  `Localization:Packages:ve:ExchangeRates`.
* Se exige HTTPS con certificado válido. El 2026-12-31 la página contestó bien así, desde Windows; falta probarlo en el contenedor del worker.

## 8. Comprobantes de retención

| ✓ | Dato | Valor cargado | Origen |
|---|------|---------------|--------|
| ☐ | Qué retenciones llevan comprobante | IVA e ISLR, uno por cada una | Ejemplo |
| ☐ | Formato del número | Año, mes y 8 cifras (`20261200000001`). **No viene puesto**: se elige al crear la serie | Ejemplo |
| ☐ | Consecutivo | Sigue de un mes a otro, no vuelve a empezar | Ejemplo |
| ☐ | Periodo fiscal impreso | El mes de la fecha del comprobante | Ejemplo |
| ☐ | Contenido | Los dos RIF, factura, número de control, total, base y tarifa del IVA, base y porcentaje de la retención y lo retenido | Ejemplo |
| ☐ | Facturas en divisas | En bolívares, a la tasa con que se registró la factura | Ejemplo |
| ☐ | Notas de crédito | Restan en el comprobante, que no puede quedar en cero ni negativo | Ejemplo |
| ☐ | Error en un comprobante | Se anula con motivo y se emite otro con número nuevo | Ejemplo |
| ☐ | Comprobante recibido de un cliente | Abona la factura con fecha del día en que se registra, no con la del comprobante | Ejemplo |

Preguntas abiertas:

* ¿Cada cuánto se debe entregar: por factura, por quincena o por mes? El sistema deja elegir los documentos y **no avisa** de los que faltan por certificar.
* ¿El consecutivo debe reiniciarse cada mes o cada año?
* ¿El de ISLR lleva el mismo formato y contenido que el de IVA? Hoy usan la misma plantilla. El de ISLR no muestra el concepto ni el sustraendo, así que base por
  tarifa no da lo retenido cuando lo hubo.
* Desde el 2027-04-19, ¿el de ISLR también lleva 14 cifras y hay que enviarlo por correo al proveedor? Hoy no se envía ninguno.

El comprobante imprime los domicilios, el correo del proveedor y espacio para la firma y la fecha de entrega. Todavía no pasa por la imprenta digital.

## 9. Libros de IVA

Salen en Reportes legales, en bolívares y para abrir en una hoja de cálculo: uno con cada documento y otro con el resumen del periodo.

| ✓ | Dato | Valor cargado | Origen |
|---|------|---------------|--------|
| ☐ | Columnas | Las de los artículos 70 a 78 del Reglamento, con una pareja de base e IVA por alícuota | Investigación |
| ☐ | Bienes suntuarios | Una sola columna de 31 %, la suma de la general y la adicional | Ejemplo |
| ☐ | Exento, exonerado y no sujeto | Una sola columna | Ejemplo |
| ☐ | Fecha de una compra | La del documento del proveedor; el periodo es el de su registro | Ejemplo |
| ☐ | Compra anulada | No sale: se anuló nuestro registro, no la factura del proveedor | Ejemplo |
| ☐ | Venta anulada | Sale con su número y en cero | Ejemplo |
| ☐ | Ventas a quien no tiene RIF | Facturas y tiquetes se resumen por día y numeración continua | Investigación; el criterio del RIF es ejemplo |
| ☐ | Retenciones de IVA | En el periodo de su comprobante: junto a su documento si es del mismo, o en un renglón propio. El de un cliente cuenta desde el día en que se registra | Ejemplo |
| ☐ | Documento soporte | No va en el libro de compras | Ejemplo |

* Una venta sale con su número de control cuando la imprenta digital se lo asigna. Sin él, la columna queda vacía y **el libro no avisa**.
* El IGTF cobrado no aparece. Las importaciones y exportaciones no tienen columnas propias.

## 10. Archivos para el portal

Ninguno se ha cargado en el portal. Se armaron con guías de terceros: **es lo primero que hay que probar**.

**Retenciones de IVA** (TXT, una quincena). Sale de los comprobantes emitidos en esos días.

| ✓ | Dato | Valor cargado | Origen |
|---|------|---------------|--------|
| ☐ | Formato | 16 columnas separadas por tabulador, sin títulos | Investigación |
| ☐ | Código de factura y de nota de crédito | 01 y 03 | Investigación |
| ☐ | Notas de crédito | En positivo: el portal las resta | Investigación |
| ☐ | Varias alícuotas | Una línea por cada una; lo exento, en la más alta. Lo retenido se reparte según su IVA | Ejemplo |
| ☐ | Alícuota de 31 % | Se escribe `31.00` | Ejemplo |
| ☐ | Números de más de 20 caracteres | Se dejan los últimos 20 | Ejemplo |
| ☐ | Proveedor sin RIF | `0` | Ejemplo |
| ☐ | Número del comprobante | 14 cifras; con otro formato no se genera el archivo | Investigación |

**Retenciones de ISLR** (XML, un mes). Sale de las compras registradas en el mes cuyos productos tienen concepto de retención.

| ✓ | Dato | Valor cargado | Origen |
|---|------|---------------|--------|
| ☐ | Etiquetas | `RelacionRetencionesISLR` y `DetalleRetencion`, con siete datos | Investigación |
| ☐ | Códigos, natural residente y jurídica domiciliada | Honorarios 002 y 004, comisiones 018 y 020, servicios 053 y 055, arrendamiento 057 y 059, fletes 071 y 072, publicidad 083 y 084 | Investigación |
| ☐ | Códigos de no residentes | **No hay**: una compra así impide generar el archivo | Sin cargar |
| ☐ | Pagos sin retención | Van con 0 % | Investigación |
| ☐ | Sustraendo | No se escribe: se supone que lo aplica el portal | Ejemplo |
| ☐ | Facturas de más de 10 caracteres | Se dejan los últimos 10, sin guiones | Investigación |
| ☐ | Nota de crédito | Resta de su factura si es del mismo mes. **Si no, queda fuera** y hay que declararla aparte | Ejemplo |

Preguntas abiertas:

* ¿Cómo distingue el portal las dos quincenas? El archivo solo lleva año y mes.
* ¿Qué archivo se entrega cuando no hubo retenciones? Hoy el sistema avisa que no hay nada que informar.
* ¿El periodo del ISLR es el de la factura o el del pago? Se usa la fecha en que se registra la compra.

## 11. Calendario 2027

| ✓ | Obligación | Quién | Valor cargado | Origen |
|---|------------|-------|---------------|--------|
| ☐ | IVA, anticipo de ISLR e IGTF, por quincena | Especiales | Por el último dígito del RIF | Gaceta 43.530, leída en la transcripción de un diario |
| ☐ | Retenciones de IVA, por quincena | Especiales | Las mismas fechas | Igual |
| ☐ | Retenciones de ISLR, por mes | Especiales que retienen | Por el último dígito del RIF | Igual |
| ☐ | ISLR de 2026 | Especiales | Del 29 de enero al 12 de marzo, según el dígito | Igual |
| ☐ | IVA mensual | Ordinarios que no son especiales | El 15 del mes siguiente | Investigación |
| ☐ | Retenciones de ISLR, por mes | Los demás que retienen | El 10 del mes siguiente | Investigación |
| ☐ | ISLR de 2026 | Los demás | 31 de marzo | Investigación |

* El último dígito es el **de verificación**. Falta confirmarlo.
* En las fechas fijas (10, 15 y 31 de marzo) no se corre el día no hábil: el aviso puede llegar antes, no después.
* No están: porciones estimadas de ISLR, juegos y loterías, contribución de pensiones, ejercicios que no cierran en diciembre, minería y lo municipal.
* Lo de finales de diciembre de 2027 vence en 2028. Hay que cargar el calendario nuevo cuando salga.

## 12. Conservación de documentos

| ✓ | Dato | Valor cargado | Origen |
|---|------|---------------|--------|
| ☐ | Plazo | 10 años desde el cierre del año del documento | Ejemplo |

## 13. Atributos que ya se guardan y ninguna regla usa

Actividad y municipio. También la clase de contribuyente y el dato de agente de retención del tercero: solo sirven para lo que nos retienen al vender.

## 14. Factura digital

Según la Providencia SNAT/2026/00093, que rige desde el 2027-04-19. Su texto se leyó en una transcripción, no en la Gaceta. **Solo funciona con una imprenta
simulada**: ningún número de control es real y cada PDF lleva la marca «SIMULADO, SIN VALIDEZ FISCAL». Para verla funcionar hay un
[simulador](../../tools/Erp.DigitalPrinterSimulator/README.md) que exige orden y asigna números consecutivos, como una real.

| ✓ | Dato | Valor cargado | Origen |
|---|------|---------------|--------|
| ☐ | Qué se transmite | Factura, nota de crédito y nota de débito | Ejemplo |
| ☐ | Número de control | Dos cifras de identificador y ocho de secuencia (`00-00000001`) | Investigación |
| ☐ | Fecha y hora | `DD/MM/AAAA` y `HH.MM.SS`, en 24 horas y en la zona de la sucursal | Investigación; las 24 horas son ejemplo |
| ☐ | Domicilio fiscal de la empresa | Obligatorio; se escribe en la empresa, con fecha | Investigación |
| ☐ | Dirección del cliente | Se imprime si la tiene; si no, no se exige | Ejemplo |
| ☐ | Código de operación | El código del producto (SKU) en cada línea | Investigación; que sea el SKU es ejemplo |
| ☐ | Exentos | «(E)» junto a la descripción y un total aparte | Investigación |
| ☐ | Contribuyente formal | La frase «Contribuyentes Formales del IVA», sin «(E)» en las líneas | La frase es investigación; lo segundo es ejemplo |
| ☐ | Bases | Una por alícuota. En un bien suntuario, la general y la adicional van por separado | Investigación; lo segundo es ejemplo |
| ☐ | Divisas | Los totales en las dos monedas y la tasa. Las líneas, solo en la moneda de la factura | Investigación; lo segundo es ejemplo |
| ☐ | Notas | Número, fecha, número de control y monto de la factura que corrigen | Investigación |
| ☐ | Datos de la imprenta | Nombre, RIF, providencia y su fecha, rango de números y fecha de asignación | Investigación |
| ☐ | Mención de la norma | Sale desde el 2027-04-19 | Investigación |
| ☐ | Contingencia | Si la imprenta no responde, el documento queda marcado y se envía cuando vuelva. Mientras tanto se puede anular | Ejemplo |

Preguntas abiertas:

* ¿Qué se hace con el número de una factura que se anuló antes de tener número de control? ¿Se informa? Si la imprenta exige orden, las siguientes de esa
  serie **no salen** hasta resolverlo. Quizá no se deba permitir esa anulación.
* Si en contingencia se usó un talonario en papel, ¿cómo se registra esa venta? Hoy no se puede capturar su número.
* Una nota sobre una factura anterior a la factura digital sale sin el número de control de esa factura. ¿Hay que escribirlo?
* ¿Cuándo es obligatorio enviar por la imprenta las guías de despacho y los comprobantes de retención? Hoy no se envían.
* ¿El IGTF debe aparecer en la factura? Hoy se calcula al cobrar y no se envía ni se imprime.
* Con varias sucursales, ¿basta con una serie por sucursal para cumplir lo que pide la norma?
