# ADR-0028: Mecanismo de paquetes de localización

Estado: propuesto. Desarrolla el [ADR-0008](0008-paquetes-localizacion-pais.md).

## Contexto
El ADR-0008 decidió que lo específico de un país vive en paquetes, pero cada módulo (P13–P23) definió su propia interfaz con una
lógica "por defecto" distinta. Antes de escribir el primer paquete completo hace falta un mecanismo único: qué es un paquete, cómo se
activa, cómo llegan sus datos a cada empresa y cómo se comprueba que funciona.

## Decisión
1. **Paquete = manifiesto + semillas + plugins** en un ensamblado `Erp.Localization.<ISO>`. El manifiesto (`manifest.json`) lleva código,
   país, versión semántica, versión mínima del núcleo, dependencias y formatos. Se validan al arrancar: un paquete incompatible impide
   que el proceso arranque.
2. **`Erp.Localization.Abstractions` es núcleo** y tiene todas las interfaces públicas. Los módulos piden una extensión para la empresa
   (`ILocalizationExtensions.Get<T>(paquete)`) y reciben la del paquete o la genérica. No hay `if` de país ni lógica por defecto en los
   módulos. `ITaxCalculator` no es un punto de extensión: el cálculo es uno solo y el paquete aporta reglas (`ITaxRuleProvider`).
3. **Cada empresa activa un paquete y una versión** (`company.localization_package/version`). Desplegar una versión nueva no la activa.
   Un documento de una empresa con paquete cuyas reglas no estén publicadas no se calcula (`localization.rules_not_ready`): nunca sale
   una factura sin impuestos por una siembra pendiente.
4. **Semillas versionadas** en `Seeds/<versión>/`. Cada versión trae solo lo que cambia; los datos de una versión son la suma de las
   anteriores. Las aplica el módulo `localization` desde el migrador (`up`, todas las empresas) y desde el worker cuando una empresa
   activa o cambia de paquete (`CompanyLocalizationChanged`). Repetirlo no cambia nada.
5. **Reglas por tenant, el resto por empresa.** Las reglas se publican una vez por paquete con la versión más alta activa en el tenant:
   como cada una tiene vigencia, sirven a las empresas que aún no han subido. Impuestos, documentos, atributos y plantillas se guardan
   por empresa en `localization.package_item`.
6. **Lo que el tenant cambió no se pisa**: se compara lo publicado con lo sembrado la vez anterior; lo distinto se conserva y se informa.
   Con un borrador abierto del tenant, las reglas esperan (`RulesPending`).
7. **Una versión estable (≥ 1.0.0) aplicada es inmutable**: si su contenido cambia, la siembra falla (`localization.seed_edited`).
8. **Conformidad** (`tests/Erp.LocalizationConformance`): cada paquete del repositorio pasa por todos los tipos de documento del núcleo y
   por sus casos dorados. Un tipo de documento nuevo sin flujo en la suite la hace fallar.

## Consecuencias
* Positivas:
  * Agregar un país es copiar `_Template`; las pruebas de arquitectura y de conformidad dicen si falta algo.
  * Un cambio de tarifa es una carpeta de semillas, sin código.
* Negativas:
  * Las reglas admiten un solo régimen del tercero y uno de la empresa. Un país que cruce varios necesitará más datos en `documents.taxes`
    (resuelto en el [ADR-0029](0029-paquete-colombia.md)).
  * `party.country` está declarado para las reglas pero ningún módulo lo entrega todavía.
  * Las reglas pendientes por un borrador abierto se reintentan en el siguiente `up` o activación, no al publicar el borrador.
  * `IFiscalCalendar` e `ILegalReport` aún no tienen quién los llame en producción: sus pantallas son trabajo posterior. Hoy solo los
    ejercita la suite. (A `IFiscalDocumentAdapter` lo llama el worker desde el [ADR-0030](0030-proveedor-fiscal-por-empresa.md).)

## Confirmación
* Arquitectura: ningún proyecto ni ensamblado del núcleo referencia `Erp.Localization.<ISO>`; un paquete solo usa las abstracciones.
* Conformidad: la plantilla (`XX`) y todos los paquetes instalados.
* Integración (`tests/Erp.IntegrationTests/Localization`): siembra repetida, cambio de versión, reglas cambiadas por el tenant, borrador
  abierto, semilla editada, aislamiento entre tenants, activación y migrador.
