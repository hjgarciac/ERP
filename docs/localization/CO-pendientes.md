# Colombia: qué debe validar el contador

Paquete `co` 0.2.0. **Ningún valor de esta lista está validado.** El ERP calcula con ellos para poder probarse; no use el paquete para
facturar hasta que un contador confirme o corrija cada fila. Cuando estén todas, el paquete pasa a la versión 1.0.0 y sus datos dejan de
poder editarse: los cambios siguientes van en una versión nueva.

Origen de cada valor:

* **Documento**: viene de «Requisitos fiscales para configurar un ERP en Colombia». Falta confirmarlo con la norma.
* **Ejemplo**: no está en el documento. Se puso un número para probar el mecanismo; **no tiene respaldo**.

Los archivos están en `src/Localization/Erp.Localization.CO/Seeds/0.2.0/`. Todas las vigencias empiezan el 2026-01-01 solo porque desde ahí se
cargaron los datos, no porque la norma empiece ese día: un documento con fecha anterior no calcula impuestos.

## 1. Tarifas y valores

| ✓ | Dato | Valor cargado | Origen | Archivo |
|---|------|---------------|--------|---------|
| ☐ | IVA general, reducido y exento | 19 %, 5 % y 0 % | Documento | `taxes.json`, `rules.json` |
| ☐ | UVT 2026 (hasta el 2026-12-31) | 52.374 | Documento | `value-units.json` |
| ☐ | Base mínima de retefuente, compras generales | 10 UVT | Documento | `rules.json` |
| ☐ | Base mínima de retefuente, servicios generales | 2 UVT | Documento | `rules.json` |
| ☐ | Base mínima de compras y servicios durante la suspensión | 27 y 4 UVT | Ejemplo | `rules.json` |
| ☐ | Inicio de la suspensión del Decreto 572 de 2025 | 2026-05-01 | Ejemplo: el documento solo dice «mayo» | `rules.json` |
| ☐ | Fin de la suspensión | 2026-06-30 | Documento (vuelve a regir el 1 de julio) | `rules.json` |
| ☐ | Retefuente compras: declarante y no declarante | 2,5 % y 3,5 % | Ejemplo | `taxes.json`, `rules.json` |
| ☐ | Retefuente servicios: declarante y no declarante | 4 % y 6 % | Ejemplo | `taxes.json`, `rules.json` |
| ☐ | ReteIVA, sobre el IVA | 15 % | Ejemplo | `taxes.json`, `rules.json` |
| ☐ | Impuesto al consumo | 8 % | Ejemplo | `taxes.json`, `rules.json` |
| ☐ | Ultraprocesados | 20 % | Ejemplo | `taxes.json`, `rules.json` |
| ☐ | Bebidas azucaradas | $ 200 por unidad | Ejemplo | `rules.json` |
| ☐ | Bolsas plásticas | $ 70 por unidad | Ejemplo | `rules.json` |

### ReteICA (todo es ejemplo)

El ICA se fija por mil y aquí se guarda en porcentaje: 11 por mil = 1,1 %.

| ✓ | Municipio | Actividad | Tarifa | Vigencia |
|---|-----------|-----------|--------|----------|
| ☐ | 11001 Bogotá | 4711 | 1,1 % | desde 2026-01-01 |
| ☐ | 11001 Bogotá | 6201 | 0,9 % | 2026-01-01 a 2026-06-30 |
| ☐ | 11001 Bogotá | 6201 | 1,0 % | desde 2026-07-01 (cambio inventado para probar la vigencia) |
| ☐ | 05001 Medellín | 4711 | 0,7 % | desde 2026-01-01 |
| ☐ | 05001 Medellín | 6201 | 0,8 % | desde 2026-01-01 |
| ☐ | Los dos | Las dos | Base mínima de 4 UVT por documento | desde 2026-01-01 |

**Falta la lista real** de municipios y actividades donde operan las empresas. Un municipio o una actividad que no esté en la tabla no genera
ReteICA, y el ERP no avisa.

## 2. Códigos oficiales

| ✓ | Dato | Valor cargado |
|---|------|---------------|
| ☐ | Tipos de identificación | RC 11, TI 12, CC 13, CE 22, NIT 31, pasaporte 41, PEP 47, PPT 48 |
| ☐ | Tipos de documento | Factura 01, documento soporte 05, tiquete POS 20, nota crédito 91, nota débito 92 |
| ☐ | Responsabilidades del RUT | **Inventadas** (`example_a`, `example_b`): solo sirven para probar la lista. Falta la oficial |
| ☐ | Municipios del tercero | Solo 05001 Medellín y 11001 Bogotá, los que tienen ReteICA de ejemplo. Falta la lista DANE |
| ☐ | Nota de ajuste del documento soporte | Sin cargar. La nota que lo corrige queda sin código oficial |

## 3. Cómo se decidió aplicar cada regla

El documento no lo dice con este detalle. Confirme cada criterio o diga cómo debe ser:

| ✓ | Criterio que usa el ERP hoy |
|---|------------------------------|
| ☐ | Exento calcula IVA al 0 %; excluido no lleva IVA. Son categorías de producto distintas. |
| ☐ | Cobra IVA la empresa marcada como responsable. En compras, el que diga el régimen del proveedor. |
| ☐ | Consumo, ultraprocesados, bebidas azucaradas y bolsas también dependen de que quien vende sea responsable de IVA. No hay una responsabilidad aparte. |
| ☐ | El IVA se calcula sobre el precio sin sumarle los impuestos saludables ni el de bolsas. |
| ☐ | Bebidas azucaradas: un valor fijo por unidad vendida, sin mirar mililitros ni gramos de azúcar. |
| ☐ | Retefuente: la practica quien compra si es agente de retención, según el concepto del producto y si quien vende es declarante. No se retiene a autorretenedores ni a régimen SIMPLE. |
| ☐ | Base mínima de retefuente: suma las líneas del mismo concepto en el documento. |
| ☐ | **Fecha que decide la base y la tarifa: la fiscal del documento.** El documento de requisitos dice «la fecha del pago o abono en cuenta»; coinciden si la factura se causa al registrarla, no en un anticipo. |
| ☐ | Los anticipos no llevan retención. |
| ☐ | ReteIVA: solo la practica un gran contribuyente a quien no lo es, desde la misma base mínima que la retefuente y solo en productos con concepto de retención. |
| ☐ | ReteICA: por el municipio de la **sucursal** que hace el documento y la actividad de quien vende. No mira dónde se prestó el servicio. |
| ☐ | Cada tercero y cada empresa tienen **una** actividad económica. |
| ☐ | Notas crédito y débito usan las reglas y la fecha fiscal de la factura que corrigen. |
| ☐ | Una nota débito por debajo de la base mínima no retiene, aunque sumada a la factura la supere. |
| ☐ | Una factura se puede anular mientras no esté validada; después solo se corrige con nota crédito. |
| ☐ | En contingencia tampoco se anula: el cliente ya pudo recibirla. Se corrige con nota crédito. |
| ☐ | Un documento entra en contingencia tras una hora sin poder transmitirlo. **El plazo es un ejemplo.** |
| ☐ | En contingencia conserva su número y su serie; se transmite, el mismo, cuando vuelve el servicio. |
| ☐ | Un documento rechazado se corrige y se transmite otra vez con el mismo número, sin límite de intentos ni de tiempo. |
| ☐ | Una nota no se transmite hasta que la DIAN valide la factura que corrige. |
| ☐ | Una nota solo se transmite en el ambiente donde se validó su factura. La de una factura validada en el simulador o en pruebas no llega a producción. |
| ☐ | Un documento que el simulador o el ambiente de pruebas **rechazó** sí se puede reenviar a mano por la conexión real, con su mismo número. |
| ☐ | Al validarse, la factura, el documento de punto de venta y las notas se le envían al cliente por correo. **El documento soporte no** se le envía al proveedor. |
| ☐ | El correo lleva dos adjuntos: el PDF y el XML que devuelve el proveedor, sueltos y sin comprimir. |
| ☐ | El documento pasa a «entregado» cuando el servidor de correo recibe el mensaje. No espera un acuse de recibo ni la aceptación del cliente. |
| ☐ | Si el cliente no tiene correo, el documento queda validado y sin entregar, con un aviso. No hay un plazo para entregarlo. |
| ☐ | Se envía a un solo correo: el del contacto principal o, si no tiene, el del primer contacto activo con correo. No hay un «correo de facturación» aparte. |
| ☐ | Antes de validarse, el PDF dice «sin validar todavía por el organismo fiscal». No se le envía al cliente, tampoco en contingencia. |

## 4. Lo que falta cargar o decidir

### Tasa, calendario, reportes, impresión y conservación

Todo lo de esta tabla es **inventado** o está sin confirmar.

| ✓ | Dato | Qué hay hoy | Dónde |
|---|------|-------------|-------|
| ☐ | Fuente de la tasa representativa del mercado | Conjunto `32sa-8pi3` de datos.gov.co. Contestó bien el 2026-12-25; falta confirmar que sea la fuente que se debe usar | `Localization:Packages:co:ExchangeRates` |
| ☐ | Qué tasa usa una factura en dólares | La del día del documento, o la última anterior si ese día no tiene | — |
| ☐ | Fechas del calendario fiscal | Del 11 al 20 del mes, según el último dígito del NIT sin el de verificación | `fiscal-calendar.json` |
| ☐ | Obligaciones y a quién aplican | Retención mensual, IVA bimestral, renta y exógena anuales. Faltan ICA, IVA cuatrimestral y las demás | `fiscal-calendar.json` |
| ☐ | Formatos de información exógena | Dos de ejemplo para 2026. Un año sin formatos no se puede exportar | `report-formats.json` |
| ☐ | Contenido de la factura, las notas y el documento soporte impresos | Régimen, responsabilidades, actividad, numeración y una leyenda de ejemplo | `print-fields.json`, `templates/` |
| ☐ | Años de conservación | 10 para todos los tipos | `retention.json` |

Criterios que usa el ERP y hay que confirmar:

* Los reportes incluyen lo **emitido** con fecha del periodo, esté o no validado; no incluyen lo anulado. Las notas crédito restan.
* Solo salen de facturas y notas. No incluyen retenciones sobre pagos, saldos de cartera, nómina ni ajustes contables.
* La exógena no agrupa las cuantías menores en un tercero genérico ni trae la dirección del tercero.
* La conservación se cuenta desde el 31 de diciembre del año del documento.
* El ERP no guarda el **número de la resolución** de numeración, solo el rango y las fechas: el impreso no lo muestra.

* **UVT de 2027.** Desde el 2027-01-01 un documento que necesite la UVT falla con «no hay valor para esa fecha» en lugar de usar la de 2026.
  El documento trae un valor en proyecto; se carga cuando salga la resolución.
* **Otros cambios previstos**, sin cargar porque la norma no es definitiva: IVA general para licores (1 de mayo de 2027), IVA del 5 % para algunos
  servicios digitales (2028), sobretasa de renta (2027 a 2030) y nueva tabla de renta de personas naturales.
* **Más conceptos de retefuente**: honorarios, arrendamientos, transporte, rendimientos y los demás con su base y su tarifa.
* **Exportaciones y proveedores del exterior**: no hay reglas; IVA y retenciones se comportan como con un tercero del país.
* **Autorretención de renta**: se guarda quién es autorretenedor, pero no se calcula.
* **Responsabilidades del RUT y municipio del tercero**: se eligen de una lista de `fiscal-attributes.json`, pero ninguna regla los usa.
* **Municipios**: no hay catálogo oficial. El código de la sucursal, que decide el ReteICA, y el de las direcciones se escriben a mano y no se
  comprueba que existan. El de la sucursal tampoco tiene fechas: si la
  sucursal se traslada, cambia también para documentos con fecha anterior que se emitan después.
* **Qué productos van en cada categoría** fiscal y en cada concepto de retención.

* **Documentos electrónicos**: solo está el proveedor simulado, que no transmite nada y cuyos documentos no tienen validez fiscal. Falta el
  proveedor real (sección 5) y con él: quién firma, los campos obligatorios, el CUFE, el contenido del QR, si el proveedor también le envía el correo al
  cliente (llegaría dos veces), cuánto tiempo hay para transmitir lo emitido en contingencia y qué se le entrega entretanto al cliente.

## 5. Qué debe confirmar el proveedor tecnológico

El candidato es **The Factory HKA**. No está integrado: falta su documentación técnica, y sin ella no se escribe nada para no inventar
direcciones, campos ni códigos. Se necesita el manual de integración, una cuenta de pruebas y respuestas de ejemplo para grabarlas en las pruebas.

| ✓ | Pregunta | Para qué se usa en el ERP |
|---|----------|---------------------------|
| ☐ | Direcciones de pruebas y de producción, y cómo se autentica | Los campos y las credenciales que pide la pantalla de conexión |
| ☐ | Si una cuenta puede emitir por varias empresas, y cómo se da de alta cada una | El contrato predeterminado, el del dueño del ERP |
| ☐ | Una operación que valide las credenciales sin emitir nada | Probar la conexión antes de activarla |
| ☐ | Si transmite los cinco tipos: factura, notas crédito y débito, documento soporte y tiquete POS, y la nota de ajuste del soporte | Qué se puede emitir con él |
| ☐ | Formato y campos obligatorios de cada tipo, con sus catálogos (unidades, medios de pago, municipios) | Armar el documento; hoy faltan, por ejemplo, la dirección del cliente y los impuestos por línea |
| ☐ | **Cómo se consulta un documento cuando se perdió la respuesta**: por número, por un identificador nuestro o solo por el suyo | Consultar antes de reenviar, para no duplicar |
| ☐ | Qué contesta si se envía dos veces el mismo número, también después de un rechazo | Distinguir un duplicado de un rechazo, y la respuesta nueva de la anterior |
| ☐ | Qué errores garantizan que el documento no llegó | Reintentar sin consultar |
| ☐ | Lista de códigos de rechazo y de estado, y cuánto puede tardar uno pendiente | Mostrarlos en la bandeja y decidir cada cuánto se consulta |
| ☐ | Límites de peticiones y tiempo máximo de espera | Los reintentos |
| ☐ | Quién administra los rangos de numeración, y qué pasa con uno a medio usar al cambiar de proveedor | Las series del ERP |
| ☐ | Quién firma: su certificado o el de la empresa | Si hay que guardar certificados por empresa |
| ☐ | Cómo devuelve el XML, el CUFE o CUDE y el QR | El archivo legal, el PDF y el correo |
| ☐ | Si envía el correo al cliente y si se puede apagar | Que no le llegue dos veces |
| ☐ | Cómo se emite en contingencia, con qué numeración y en qué plazo | El criterio de contingencia de la sección 3 |

## 6. Fuera de este paquete

XML, CUFE y transmisión real a la autoridad fiscal (P26, con el proveedor que se elija); certificados de retención; nómina,
RADIAN, libros fiscales y NIIF, formularios, y prorrateo de IVA.

## Cómo cargar las responsabilidades y los municipios

En `Seeds/0.2.0/fiscal-attributes.json`, cambie las `options` de `co.responsibilities` (dos veces: tercero y empresa) y de `co.municipality`.
Cada opción necesita su nombre en `Translations/es-CO.json` y `en-US.json`; si falta uno, la suite de conformidad dice cuál. Hágalo antes de
registrar datos reales: lo ya guardado con un código que se quite no se borra, y la empresa no se puede guardar hasta elegir uno válido.

## Cómo cargar un formato, un plazo o un dato impreso

Cada archivo explica sus campos en los comentarios del comienzo. En todos, el nombre visible es una traducción de `Translations/es-CO.json` y
`en-US.json`; si falta, la suite de conformidad dice cuál.

* **Formato de exógena**: agregue uno por formato y año en `report-formats.json`, con su `version`, y su nombre en
  `localization.reports.co.exogenous.formats.<código>`. Borre los dos de ejemplo.
* **Plazos**: agregue los periodos del año en `fiscal-calendar.json`. De un periodo que no esté, nadie avisa.
* **Dato impreso**: agréguelo en `print-fields.json` y su rótulo en `localization.print.<código>`.

## Cómo corregir un valor

1. Mientras el paquete sea 0.x, edite el JSON y el caso de `Golden/` que lo usa. Con el paquete ya validado, cree `Seeds/<versión nueva>/` con solo
   lo que cambia.
2. Un cambio de tarifa con fecha son dos periodos: cierre el anterior con `validTo` y agregue el nuevo con `validFrom`.
3. `dotnet test tests/Erp.LocalizationConformance` comprueba los casos dorados.
4. En la pantalla de reglas, simule el mismo caso con una fecha de cada periodo antes de publicar.
