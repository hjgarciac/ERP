# Plantilla de paquete de país

Paquete completo y funcional de un país inventado (`XX`, código reservado para uso privado en ISO 3166-1). Sirve de punto de partida
y pasa la suite de conformidad, así que en todo momento hay un ejemplo que compila y funciona. **Todos sus datos son inventados**: cada
archivo con valores de aspecto legal lleva `TODO-LEGAL`.

La plantilla no se instala: ni la Api, ni el worker ni el migrador la referencian.

```text
Erp.Localization.XX.csproj   Solo referencia Erp.SharedKernel y Erp.Localization.Abstractions
manifest.json                Código, país, versión, versión mínima del núcleo, dependencias y formatos
TemplateModule.cs            Registro de las extensiones
Parties/                     Validador de identificaciones
Documents/                   Estados fiscales y política de anulación
Fiscal/                      Adaptador del organismo, calendario y reportes legales
Seeds/<versión>/             Datos versionados: impuestos, reglas, documentos, atributos, plantillas
Translations/                Textos en es-CO y en-US
Golden/                      Perfil de prueba y casos dorados (no se incluyen en el paquete)
```

## Cómo agregar un país

El ejemplo es Ecuador (`EC`). **Ningún paso toca el código del núcleo.** Si uno lo exige, falta un punto de extensión: agréguelo a
[`Erp.Localization.Abstractions`](../Erp.Localization.Abstractions) de forma genérica, con una implementación por defecto, y siga aquí.

### 1. Levantamiento

Con un contador del país, reúna y archive con su fuente: impuestos, tarifas y vigencias; retenciones y quién las practica; tipos de
identificación y su algoritmo; documentos obligatorios, numeración y estados; hasta cuándo se puede anular; formato y ambiente de
pruebas del organismo; libros, declaraciones y vencimientos. Lo que no esté confirmado entra como `TODO-LEGAL`.

### 2. Crear el paquete

1. Copie esta carpeta a `src/Localization/Erp.Localization.EC` y renombre el proyecto, el espacio de nombres y las clases.
2. Cambie `xx` por `ec` en el manifiesto, los códigos, las traducciones y los casos dorados.
3. Deje **una sola** carpeta de semillas, `Seeds/0.1.0`, y ponga `"version": "0.1.0"` en `manifest.json`, con la moneda base, el
   idioma, la zona horaria (IANA) y el formato de fecha del país.
4. Agréguelo a la solución: `dotnet sln add src/Localization/Erp.Localization.EC`.

Mientras la versión sea menor que `1.0.0` el paquete está *en construcción*: sus semillas se pueden editar. En cuanto trae reglas se le
exigen casos dorados. Desde la `1.0.0` una versión publicada no se edita (paso 9).

Con `"preview": true` en el manifiesto, además, solo lo ven y lo activan los tenants de prueba (ADR-0038): así se integra por partes sin que lo
vea un cliente. Se quita al llegar a la `1.0.0`.

### 3. Datos fiscales

En `Seeds/<versión>/`. Los archivos admiten comentarios; un campo desconocido es un error.

| Archivo | Contenido |
|---------|-----------|
| `taxes.json` | Impuestos y retenciones, con sus tarifas por fecha. `certificate`, solo en una retención: quien retiene entrega un comprobante (ADR-0040) |
| `rules.json` | Cuándo se aplica cada tarifa. `set`: `taxes` (documentos) o `payment_taxes` (pagos) |
| `fiscal-calendar.json` | Vencimientos por obligación, periodo y última cifra de la identificación (opcional). Con `includesCheckDigit`, la última cifra es el dígito de verificación |
| `report-formats.json` | Columnas de los reportes legales, por año y versión (opcional) |
| `print-fields.json` | Datos que se imprimen en cada documento (opcional): atributos, campos de país, numeración, leyendas, dirección o correo del tercero, hora de emisión y código del producto |
| `retention.json` | Años de conservación por tipo de documento (opcional) |
| `value-units.json` | Unidad de valor del país, un valor por periodo; en una condición: `{ "units": 10, "of": "ec_unit" }`. Con `rate` (`currency`, `rateType`) depende de una tasa de cambio (ADR-0039) |
| `product-tax-categories.json` | Categorías fiscales de los productos |
| `product-withholding-categories.json` | Conceptos de retención de los productos, aparte de su categoría fiscal |
| `fiscal-attributes.json` | Datos del tercero (`party`) y de la empresa (`company`). `options` da los valores admitidos; `taxInput` los entrega a las reglas; `multiple` admite varios a la vez (sin `taxInput`) |

Las condiciones de `taxes` pueden usar `document.type`, `document.currency`, `party.country`, `line.tax_category`,
`line.withholding_category`, `line.has_product`, `branch.municipality` y, del tercero (`party.`) y de la empresa (`company.`),
`tax_regime`, `income_regime`, `taxpayer_class`, `withholding_agent`, `self_withholding` y `activity`; del tercero, además, `withholding_profile`. Solo las retenciones pueden
comparar `withholding.base_amount` (lo del mismo concepto en el documento) y `document.base_amount`, y calcularse sobre otro impuesto con
`tax.base_tax`. Una comparación con un dato que falta es falsa, también `neq`: para «no es» use `not`. Las de `payment_taxes`,
`payment.kind`, `payment.method`, `payment.currency`, `payment.foreign_currency`, `payment.base_amount`, `branch.code` y `company.taxpayer_class`. Formato de las condiciones:
[ADR-0014](../../../docs/adr/0014-motor-de-reglas.md). Si el cálculo no cabe en reglas, implemente `ITaxRuleProvider` y regístrelo con
`UseTaxRules`.

A una retención se le puede restar un importe de la base antes del porcentaje, una vez por concepto y documento: `tax.base_deduction` y, si está en
una unidad de valor, `tax.base_deduction_unit`. Las unidades con `rate` solo sirven en `taxes`; el documento guarda el valor que usó. Los tenants
del país necesitan entonces un plan con varias monedas y tasas registradas. Hay un ejemplo de todo en `Seeds/1.2.0`.

### 4. Identificación

Declare los tipos en `id-types.json` (con su código legal) y valídelos con un `IPartyIdValidator`. Escriba pruebas unitarias del dígito
de verificación con números reales publicados por el organismo.

### 5. Documentos y numeración

* `document-types.json` relaciona cada documento legal (factura, nota crédito, guía, retención...) con el tipo del núcleo.
* `IDocumentStatePolicy` agrega los estados fiscales y sus transiciones; `OnIssue` es la que se aplica sola al emitir.
* `IAnnulmentPolicy` decide si un documento se anula o solo se corrige con nota crédito.
* `templates/<modulo.tipo>.liquid` es la impresión, con las leyendas obligatorias.

La numeración (resoluciones, rangos, prefijos) se configura por empresa en Organización; no va en el paquete.

### 6. Adaptador fiscal

Implemente `IFiscalDocumentAdapter`: armar, enviar, consultar, contingencia y anular ante el organismo. Reglas:

* Nunca se llama dentro de la transacción de negocio: lo ejecuta un worker.
* Toda operación puede repetirse sin efectos dobles.
* Hay un adaptador por paquete y puede haber varios proveedores: declárelos en `Providers`, con los datos que pide cada uno. Cada empresa elige el
  suyo y el adaptador recibe esa conexión en cada llamada (ADR-0030). Empiece por el código del país los códigos de proveedores y campos
  (`xx_simulated`): sus traducciones son comunes a toda la instalación y una clave repetida no deja arrancar.
* `FiscalEnvironment.Simulated` responde sin red y siempre igual: con él corre la suite, que usa el **primer** proveedor que lo tenga. El núcleo solo lo
  permite en tenants de prueba.
* Conteste `Postponed` si el proveedor exige orden y falta un documento anterior: se reintenta sin contar como caída (ADR-0042).
* Conteste `Unavailable` solo si es seguro que el documento no llegó; si se perdió la respuesta, `NoResponse`: el núcleo consulta antes de
  reenviar. Un `Result` fallido es un error que reintentar no arregla.
* Con un documento aceptado devuelva su `FiscalReceipt`: código definitivo, texto del QR y archivo legal. El núcleo los guarda, los pone en el PDF y
  se los envía al tercero. Si la norma usa un segundo número que asigna el proveedor, va en `ControlNumber`; otros datos suyos que se impriman, en
  `Details` (la plantilla los lee en `fiscal.control_number` y `fiscal.details`). Lo que el sobre necesite del producto, del tercero y de lo que se corrige
  llega solo con `UsesDetails` (ADR-0042). `DeliveryOf` dice qué tipos de documento se le envían y qué transición se aplica al hacerlo.
* Las credenciales llegan en la conexión: nunca en el repositorio, en un log ni en un mensaje de error.

### 7. Contabilidad y reportes

Los vencimientos y los reportes en columnas son datos: `fiscal-calendar.json` y `report-formats.json`. Para cada reporte registre una clase que
herede de `SeededLegalReport` con su código. Implemente `ILegalReport` solo si el archivo no cabe en columnas: con `UsesDetails` recibe los números
del documento del tercero y el documento que corrige cada nota; con `UsesCertificates`, los comprobantes de retención (ADR-0041). `DelimitedText`
escribe texto separado. Implemente `IFiscalCalendar` solo si el plazo no depende de la identificación. Lo que se imprime está en `print-fields.json` y `templates/`; los trozos compartidos empiezan por `_`, y una
versión puede usar los de las anteriores sin copiarlos. Sus nombres visibles son las traducciones `localization.reports.<código>` y `localization.obligations.<código>`. Las cuentas contables no
van aquí: las asigna cada cliente en su formato de exportación.

### 8. Conformidad y casos dorados

```powershell
dotnet test --project tests/Erp.LocalizationConformance
```

La suite encuentra el paquete sola. Para cada tipo de documento del núcleo lo calcula, numera, emite, imprime, transmite (simulado),
anula o acredita y exporta. Además ejecuta cada `Golden/*.json`:

* `profile.json`: la empresa y el tercero con los que se prueba, y una categoría gravada.
* Un archivo por caso, con el documento y el resultado exacto. `company` y `party` cambian lo que haga falta del perfil, y
  `rates` registra las tasas de cambio que necesite.

Cada tarifa necesita al menos un caso. **Los resultados esperados los calcula y valida un contador del país**, no el
sistema: si no, el caso solo comprueba que el error es estable.

### 9. Publicar y activar

1. Quite los `TODO-LEGAL` resueltos, suba la versión a `1.0.0` y mueva las semillas a `Seeds/1.0.0`.
2. Referencie el proyecto en `src/Host/Erp.Api`, `src/Host/Erp.Worker` y `tools/Erp.Migrator`, que son quienes arman la instalación.
3. Despliegue y corra `dotnet run --project tools/Erp.Migrator -- up`.
4. Active país, paquete y versión en la empresa de un tenant piloto (Organización → Empresas). El worker aplica las semillas; `up`
   también las aplica a todas las empresas que ya tengan el paquete.
5. Tras el piloto, inclúyalo en el plan comercial.

**Cambios posteriores.** Cree `Seeds/1.1.0` solo con lo que cambia y suba la versión del manifiesto. Los elementos se identifican por su
código y reemplazan al anterior completo; `removed.json` quita los que sobran. Un cambio de tarifa cierra la anterior con `validTo` y
abre otra con `validFrom` (vea `Seeds/1.1.0`): los documentos viejos siguen con su versión de reglas. Editar las semillas de una versión
estable ya aplicada hace fallar el migrador (`localization.seed_edited`).
