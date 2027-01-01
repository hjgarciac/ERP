# Venezuela: qué debe validar el contador

Paquete `ve` 0.3.0, en vista previa: solo lo activan los tenants de prueba. **Ningún valor de esta lista está validado.** Los documentos se imprimen
con la leyenda «Documento de prueba, sin validez fiscal». Lo que falta construir está en el [plan](VE-plan.md).

Origen de cada valor:

* **Investigación**: sale de las fuentes del plan (firmas, prensa y blogs). Falta confirmarlo con la Gaceta Oficial.
* **Ejemplo**: no se encontró fuente. Se puso un valor para poder probar; **no tiene respaldo**.

Los datos están en `src/Localization/Erp.Localization.VE/Seeds/`: las secciones 1 a 3 en `0.1.0/`, las 4 a 7 en `0.2.0/` y la 8 en `0.3.0/`. Todas las vigencias empiezan el 2026-01-01 porque desde ahí se cargaron, no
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
| ☐ | Anulación | Se puede anular mientras no se transmita; hoy nada se transmite | Ejemplo |
| ☐ | Textos de la factura y las notas | Condición ante el IVA y clase de contribuyente | Ejemplo |

La factura **aún no imprime** la hora de emisión, el número de control, el domicilio fiscal ni los impuestos en bolívares cuando es en divisa. El núcleo
no entrega esos datos a las plantillas; se agregan antes de la fase 6. El número de control de **nuestras** facturas lo asigna la imprenta digital; el de las
facturas del proveedor ya se guarda (sección 8).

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
* ¿Lleva código en el archivo de retenciones? No se cargó ninguno.

El comprobante **aún no imprime** los domicilios fiscales ni un espacio para firma y sello.

## 9. Atributos que ya se guardan y ninguna regla usa

Actividad y municipio. También la clase de contribuyente y el dato de agente de retención del tercero: solo sirven para lo que nos retienen al vender.
