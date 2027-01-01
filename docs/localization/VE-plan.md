# Venezuela: plan del paquete `ve`

Estado: en curso. Investigación cerrada el 2026-12-31. Están hechas las fases 0 ([ADR-0038](../adr/0038-opciones-por-pais-del-tenant.md)), 1 y 2
([ADR-0039](../adr/0039-unidades-ligadas-a-una-tasa-y-descuento-de-la-base.md)). La 3, la 4
([ADR-0040](../adr/0040-comprobantes-de-retencion.md)) y la 5 ([ADR-0041](../adr/0041-libros-archivos-y-calendario-fiscal.md)) están construidas y esperan
que un contador [las valide](VE-pendientes.md). De la 6 está la parte simulada ([ADR-0042](../adr/0042-numero-de-control-del-proveedor-autorizado.md)):
falta elegir una imprenta digital.

**Ningún valor legal de este documento está validado.** Salen de firmas, prensa y blogs, no de la Gaceta Oficial. Entran al paquete como
`TODO-LEGAL` y un contador venezolano los confirma antes de la versión 1.0.0.

## 1. Conclusión

* La mayor parte es un paquete nuevo, `src/Localization/Erp.Localization.VE`, sin tocar `Erp.Localization.CO`.
* **No alcanza solo con datos.** El núcleo necesita seis extensiones genéricas (sección 4). Todas son opcionales y, sin usarlas, el cálculo
  queda como hoy.
* **Instalar un segundo paquete habría afectado a Colombia**: sus usuarios habrían visto las identificaciones y categorías venezolanas en los
  formularios. Por eso la fase 0 fue primero.
* La norma está cambiando estos días. Lo más delicado es la unidad tributaria (UT), que pasó de un valor fijo a depender del euro.

## 2. Qué dice la norma

| Tema | Situación | Certeza |
|---|---|---|
| IVA | General 16 %, reducida 8 %, adicional suntuaria 15 %. La reforma pasó primera discusión el 2026-12-09; no se halló publicada. No cambia tarifas y elimina el recargo a divisas, que nunca se activó por decreto | Media |
| Retención de IVA | La practican los sujetos pasivos especiales: 75 %, o 100 % en casos señalados (IVA sin discriminar, factura sin requisitos, proveedor marcado en el portal). Al pago o abono en cuenta, lo primero. Se entera por quincena (Gaceta 43.171) | Alta |
| Retención de ISLR | Decreto 1.808, por concepto y tipo de persona. Al residente natural se le resta un sustraendo: UT × tarifa × 83,3334 | Media |
| ISLR, reforma | Gaceta 7.122, vigente desde el 2026-12-29. No se hallaron cambios al Decreto 1.808 | Media |
| UT | Era Bs 43. Desde el 2026-12-31 sigue el tipo de cambio de la moneda de mayor valor del BCV (hoy el euro) hasta el 2028-12-31; después, el INPC mensual (Gaceta 7.120, art. 356) | Alta en la regla; **no se halló qué día de cambio se usa** |
| IGTF | 3 % sobre lo que un sujeto pasivo especial cobra en divisas o cripto fuera de la banca. En bolívares, 0 % | Media |
| Sujetos pasivos especiales | Umbrales nuevos desde el 2026-11-01, medidos en veces el tipo de cambio (SNAT/2026/000099) | Alta |
| Facturación | SNAT/2026/00093, vigente el **2027-04-19**: medio digital (portal, imprenta digital o proveedor autorizado) o máquina fiscal. El talonario queda para contingencia y la forma libre desaparece | Alta |
| Contenido de la factura | Hora de emisión, número de control y, en divisas, ambos importes con su tasa | Media |
| Comprobantes de retención | Número de 14 caracteres: `AAAAMM` + 8 dígitos | Alta |
| Calendario 2027 | Publicado (Gaceta 43.530), por último dígito del RIF. Las fuentes discrepan en la primera fecha: 4 u 8 de enero | Baja en las fechas |

Tarifas de ISLR para empezar (natural residente / jurídica domiciliada): honorarios 3 / 5, servicios 1 / 2, arrendamiento de inmuebles 3 / 5, fletes 1 / 3,
publicidad 3 / 5, comisiones 3 / 5. Para no residentes las fuentes no coinciden: esas reglas no se cargan hasta confirmarlas.

**Por qué importa la UT.** El mínimo para retener es 83,3334 UT. Con Bs 43 son unos Bs 3.583; si la UT valiera un euro a unos Bs 1.010 (cifra vista en
el pie de una página de prensa), serían unos Bs 84.000. Un valor viejo retendría a quien no corresponde.

## 3. Paquete `ve` (datos y plugins)

| Archivo | Contenido |
|---|---|
| `manifest.json` | `ve`, `VE`, 0.2.0, VES, `America/Caracas`, `dd/MM/yyyy` |
| `id-types.json`, `Parties/` | `ve_rif` (letra V, E, J, P, G o C + 8 dígitos + verificador), `ve_ci`, `ve_passport` |
| `fiscal-attributes.json` | Régimen de IVA (ordinario, formal), clase (especial, no especial), persona para ISLR (natural o jurídica, residente o no), agente de retención, porcentaje de retención de IVA del proveedor, actividad y municipio |
| `product-tax-categories.json` | General, reducida, suntuaria, exenta, no sujeta, exportación |
| `product-withholding-categories.json` | Honorarios, servicios, arrendamiento, fletes, publicidad, comisiones |
| `taxes.json`, `rules.json` | `iva`, `ret_iva`, `ret_islr` e `igtf` (este en `payment_taxes`) |
| `value-units.json` | `ve_ut`: Bs 43 hasta el 2026-12-30; después, ligada al euro |
| `document-types.json`, `templates/`, `print-fields.json` | Factura, notas, guía de despacho y comprobantes; importes en Bs y divisa, tasa, hora y número de control |
| `fiscal-calendar.json`, `report-formats.json`, `retention.json` | Vencimientos 2027, formatos y años de conservación |
| `Rates/` | Fuente BCV de USD y EUR a VES |
| `Fiscal/` | Adaptador de imprenta digital (primero simulado), libros de compras y ventas, TXT de retenciones de IVA y XML de ISLR |
| `Golden/` | Al menos un caso por tarifa, más los bordes: justo bajo y sobre el mínimo, 75 % y 100 %, cambio de UT del 30 al 31 de diciembre, pago mixto Bs y USD |

Las retenciones que un cliente nos practica **no** se calculan al vender, como sí hace Colombia: se registran cuando llega su comprobante (4.4).

El dígito del RIF es módulo 11 con pesos 3-2-7-6-5-4-3-2 y la letra por 4 (V=1, E=2, J=3, P=4, G=5). No encontré fuente que lo publique: la fórmula es de
conocimiento general y coincide con ocho RIF de instituciones conocidas (`VenezuelanPartyIdValidatorTests`). Falta confirmarla y conocer el valor de la
letra C.

## 4. Lo que hay que agregar al núcleo

Todo con nombres neutros (regla 3). El punto 1 está en el ADR-0038; el 2, el 3 y las reglas del 5, en el ADR-0039; el 4, en el ADR-0040; el 6 y los reportes
del 5, en el ADR-0041; la impresión del 5, en el ADR-0042.

1. **Mostrar solo lo del país del tenant (hecho).** Las identificaciones, los atributos, las categorías y las fuentes de tasas se filtran por los países de
   las empresas del tenant, más lo que ya esté asignado. Además, el manifiesto admite `preview`: un paquete así solo se activa en tenants de prueba. Solo lo
   llevará `ve`; `co` sigue igual aunque sea 0.2.0.
2. **Unidad de valor ligada a una tasa de cambio (hecho).** El valor iba fijo dentro de cada versión de reglas y habría que publicar una por día. La unidad
   puede decir «una unidad de tal moneda, con tal tipo de tasa», y el documento guarda el valor usado para recalcular igual.
   * Las tasas exigen la funcionalidad `multi_currency` del plan: los planes de Venezuela deben incluirla.
3. **Retención con sustraendo (hecho).** Campo opcional que descuenta un importe de la base, una vez por concepto y documento, repartido entre las líneas.
   * El sustraendo se publica como importe que se resta del impuesto. Se escribe como descuento de la base: 83,3334 unidades.
4. **Comprobantes de retención (hecho)**, emitidos y recibidos, con PDF, permisos y pantallas. El recibido abona la factura en cartera. La numeración tiene un
   formato opcional con periodo y ceros a la izquierda, y las compras guardan el número de control del proveedor.
5. **Más datos para las reglas y para lo fiscal.**
   * Reglas de pagos: clase de contribuyente de la empresa (hecho). Sin ella no se distingue quién cobra IGTF.
   * Reglas de documentos: perfil de retención del tercero, para 75 % o 100 % (hecho).
   * Reportes: número de control y de la factura del proveedor, documento corregido y comprobantes (hecho). Faltan los impuestos sobre el pago, para el IGTF.
   * Impresión: hora de emisión, domicilios, código del producto, número de control e importes en la moneda de la empresa (hecho).
6. **Calendario con dígito de verificación (hecho).** La terminación se tomaba sin él; en el RIF el último dígito es ese (por confirmar).

### Tablas

| Esquema | Cambio |
|---|---|
| `purchasing` | Nuevas `withholding_certificate` y `withholding_certificate_line`; `control_number` en la referencia del proveedor |
| `receivables` | Nuevas `withholding_received` y `withholding_received_line` |
| `organization` | Formato y periodo opcionales en la serie de numeración |
| `localization` | `control_number` y `receipt_details jsonb` opcionales en `fiscal_submission` |
| `sales`, `purchasing` | `tax_unit_values jsonb` opcional en los documentos |

Las nuevas llevan `tenant_id` primero en la clave y los índices, RLS, auditoría y trigger de inmutabilidad. Las columnas nuevas son opcionales: no se
reescriben datos. Tarifas, atributos y formatos no necesitan tablas: van en `localization.package_item` y en el motor de reglas.

## 5. Garantías para Colombia

1. Ningún PR toca `src/Localization/Erp.Localization.CO`. Lo comprueba el CI en las ramas `feat/ve-*`.
2. Los 22 casos dorados y las pruebas de Colombia pasan **sin editarse**. Si una falla, se corrige el cambio, no la prueba.
   `PartiesApiTests` ya fija la lista exacta de identificaciones colombianas: detectaría la fuga del punto 4.1.
3. `CountryIsolationTests`: con otro país instalado, las opciones de terceros y productos de un tenant colombiano son idénticas a las de antes.
4. También allí: un tenant con una empresa de cada país calcula cada una con sus reglas. Que un tenant no vea comprobantes de otro lo prueba
   `VenezuelanCertificateTests`.
5. Los campos nuevos de las reglas son opcionales (ADR-0014): las versiones publicadas siguen valiendo.

## 6. Fases

Cada fase es uno o varios PR desde `main` actualizada, con CI en verde.

| Fase | Entrega | Terminada cuando |
|---|---|---|
| **0. Aislamiento (hecha)** | 4.1 y las pruebas de la sección 5 | Colombia no cambia con la plantilla `XX` instalada como segundo país |
| **1. Base (hecha)** | Paquete 0.1.0: RIF, atributos, categorías, IVA, documentos, plantillas, traducciones | Una empresa de prueba emite una factura con IVA y pasa la conformidad |
| **2. Cálculo (hecha)** | 4.2, 4.3 y las reglas de 4.5 (ADR-0039) | Casos de unidad variable y sustraendo con datos de la plantilla |
| **3. Retenciones, IGTF y tasa (construida, sin validar)** | Paquete 0.2.0: `ret_iva`, `ret_islr`, `igtf` y fuente BCV | Casos dorados revisados por el contador |
| **4. Comprobantes (construida, sin validar)** | Paquete 0.3.0: 4.4, número de control y pantallas | Se emite uno en compras y se registra uno en cartera, con pruebas de permiso, tenant y concurrencia |
| **5. Libros y calendario (construida, sin validar)** | Paquete 0.4.0: libros, TXT, XML, 4.6 y vencimientos 2027 | El contador valida los archivos en el portal |
| **6. Factura digital (simulada construida; falta la real)** | Paquete 0.5.0: número de control, contenido de la norma y [simulador de imprenta](../../tools/Erp.DigitalPrinterSimulator/README.md). Después, una imprenta digital real | Factura aceptada en el ambiente de pruebas del proveedor |
| **7. Piloto** | Validación completa y versión 1.0.0 | Sin `TODO-LEGAL`; se quita `preview` |

La fase 0 debe entrar antes que la 1: la suite exige que todo paquete del repositorio esté instalado en la Api, así que el proyecto se vuelve visible en
cuanto se agrega. Las fases 4 y 5 no dependen de la 6.

**Fuera de alcance:** máquina fiscal (necesita un programa local que hable con el equipo), nómina y contribución de pensiones, declaración de ISLR y ajuste
por inflación, y retenciones municipales, que se agregan después como datos.

## 7. Riesgos

| Riesgo | Manejo |
|---|---|
| Aún no sale el Manual Técnico de facturación digital | El simulado permite avanzar; la fase 6 real espera al proveedor |
| Hasta el 2027-04-19 siguen las reglas anteriores, con máquina fiscal obligatoria en ciertos sectores | No ofrecer tiquete de mostrador en Venezuela antes de esa fecha |
| El BCV no publica una API que haya podido encontrar | Fuente reemplazable y carga manual. Falta un aviso cuando la tasa envejece |
| La reforma del IVA puede publicarse durante el proyecto | Versión nueva de semillas con sus fechas, sin código |
| No está claro qué norma rige la homologación del software | Consultarlo antes del piloto |

## 8. Para decidir

1. **Medio de emisión inicial.** Recomiendo solo imprenta digital: sirve antes y después de abril. La forma libre obligaría a capturar números de control
   preimpresos para algo que desaparece.
   * **Falta elegir la imprenta digital y tener acceso a su ambiente de pruebas.** Conviene preguntarle si exige recibir los documentos en orden, cuánto
     tarda en asignar el número, cómo anula y si recibe guías y comprobantes de retención. Sirve de ejemplo la
     [documentación pública de Unidigital](https://docs.unidigital.global/).
2. **Fuente de la tasa.** Recomiendo leer el sitio del BCV, con carga manual de respaldo; un servicio pago solo si resulta inestable.
3. **Contador.** Hace falta uno venezolano desde la fase 3.

### Preguntas para el contador

* ¿Qué UT se usa en una retención: la del día del pago, la del abono en cuenta o la del periodo? ¿Se redondea?
* ¿El sustraendo se aplica por pago, por factura o por mes?
* ¿El IGTF va en la factura, en un documento aparte o en ambos? ¿Y si se cobra después de facturar?
* ¿Qué medios de pago en divisas llevan IGTF? ¿Y una transferencia desde una cuenta en divisas de un banco nacional?
* ¿Cuándo se reinicia el secuencial de los comprobantes?
* ¿Tarifas y bases de ISLR para no residentes? ¿Códigos de concepto y formatos oficiales vigentes del TXT y el XML?
* ¿El último dígito del calendario es el verificador?

## 9. Fuentes

* Archivos del portal: [Portal SENIAT](https://portalseniat.com/retenciones-iva-islr), [LS Tributos](https://www.lstributos.com/)
* Libros: [Andes Ventas](https://andesventas.com/blog/libro-de-ventas-seniat), [R. Solitario](https://rsolitario.com/)
* Código Orgánico Tributario y UT: [Nayma Consultores](https://naymaconsultores.com/reforma-tributaria-2026-descarga-gacetas-7120-7121/),
  [La Verdad de Monagas](https://laverdaddemonagas.com/2026/12/31/nueva-unidad-tributaria/)
* ISLR: [reforma, Finanzas Digital](https://finanzasdigital.com/reforma-del-islr-elimina-el-impuesto-a-los-grandes-patrimonios),
  [tabla, FinanzasVE](https://finanzasve.com/tabla-de-retenciones-islr/), [tabla, Andes](https://www.andesventas.com/blog/retenciones-islr-decreto-1808)
* IVA: [retención, Finanzas Digital](https://finanzasdigital.com/gaceta-oficial-43171-seniat-agentes-retencion-iva-2025/),
  [reforma, Bitácora Económica](https://bitacoraeconomica.com/reforma-parcial-de-la-ley-del-iva-mantiene-alicuota-en-16-y-grava-servicios-digitales-y-petroleros/)
* IGTF: [Código Next](https://www.codigonext.com/recursos/igtf-factura-venezuela/)
* Facturación: [LEĜA](https://lega.law/lega-informa/providencia-facturacion-2026/),
  [CLG Consulting](https://clgconsultingca.com/nueva-providencia-facturacion-seniat-2026/),
  [LS Tributos](https://www.lstributos.com/2026/10/providencia-facturacion-2026.html)
* Sujetos pasivos especiales: [LEĜA](https://lega.law/lega-informa/providencia-spe-2026/)
* Calendario 2027: [Finanzas Digital](https://finanzasdigital.com/seniat-publica-el-calendario-fiscal-2027/),
  [Nayma Consultores](https://naymaconsultores.com/calendario-seniat-2027/)
