---
status: propuesto
date: 2026-12-31
---

# ADR-0039: Unidades de valor ligadas a una tasa y descuento de la base en las retenciones

## Contexto y problema
El motor de impuestos (ADR-0014) supone dos cosas que no se cumplen en todos los países:

* Que una **unidad de valor** cambia pocas veces al año. Su valor se copia en cada versión de reglas al publicarla. Si depende de una tasa de cambio diaria,
  habría que publicar una versión por día.
* Que una retención es un porcentaje de la base completa. En algunos países antes se resta un importe fijo, una sola vez por concepto y documento.

¿Cómo se admiten las dos cosas sin que cambie nada donde no se usan, y de modo que un documento viejo se siga recalculando igual?

## Factores de decisión
* Un documento emitido debe dar siempre el mismo resultado, aunque después se corrija la tasa.
* Las reglas y las semillas que ya existen no pueden cambiar de resultado ni de formato.
* El motor de reglas no consulta otros módulos: recibe datos y responde.
* Las tasas son una funcionalidad del plan. Quien no use una unidad así no debe necesitarlas.

## Opciones consideradas
Para la unidad:
* Ligarla a una moneda y a un tipo de tasa, y guardar en el documento el valor usado.
* Un trabajo diario que publique una versión de las reglas con el valor del día.
* Pasar la tasa como un atributo más de las condiciones.

Para lo que se resta:
* Un campo opcional en el resultado de la regla.
* Un `ITaxRuleProvider` en el paquete de cada país que lo necesite.

## Decisión
Se eligen la unidad ligada y el campo opcional. Publicar a diario llenaría el historial de versiones que nadie decidió y dejaría un día sin reglas si el trabajo
falla. Con un atributo, cada regla tendría que hacer la cuenta, y las condiciones no multiplican. Un `ITaxRuleProvider` obligaría a cada país a repetir en
código el reparto, los mínimos y las correcciones.

**Unidad ligada**
* `rate` (`currency`, `rateType`) es opcional en la unidad. Con él, `value` dice cuántas unidades de esa moneda vale, y se multiplica por la tasa hacia la moneda de
  la empresa. La versión publicada congela el vínculo, no el valor del día.
* La tasa es la de la fecha del documento: la última registrada ese día o, si no hay, la que daría el módulo de monedas para esa fecha.
* Se busca solo cuando una regla la necesita. Si no hay tasa, falla ese documento con el error de monedas; los demás se emiten.
* El documento guarda en `tax_unit_values` el valor, la tasa y su fecha. Un emitido se recalcula con eso y nunca vuelve a consultar la tasa.
* Una nota usa los valores del documento que corrige. Si corrige varios con valores distintos, se rechaza (`documents.tax_rules_mismatch`) y se hace una por cada uno.
* Solo la admiten los tipos de reglas que guardan el valor (`RuleDefinition.AllowsLinkedUnits`): hoy, los impuestos de documentos. Los demás la rechazan al
  guardar la regla.

**Descuento de la base**
* `tax.base_deduction` es el importe y `tax.base_deduction_unit`, opcional, su unidad. Sin unidad está en la moneda de la empresa.
* Se retiene `(base − descuento) × tarifa`. El descuento se reparte entre las líneas del concepto en proporción a su base; si no queda nada, no se retiene.
* La base que se guarda e informa es la completa. Por eso, en estas retenciones, base × tarifa no da el valor retenido.
* Una nota devuelve la parte proporcional: la mitad de la factura devuelve la mitad de lo retenido.
* No se combina con `tax.base_tax` ni con impuestos que se suman: la regla se rechaza al calcular.

**Datos nuevos para las condiciones**: el perfil de retención del tercero (`party.withholding_profile`) en los documentos y la clase de contribuyente de la empresa
(`company.taxpayer_class`) en los pagos.

## Consecuencias
* Positivas:
  * Una unidad que cambia a diario no exige publicar reglas.
  * Los dos casos se configuran con datos, desde el paquete o desde la pantalla de reglas.
  * Quien no los usa no nota nada: la columna queda en `null` y no se consultan tasas.
* Negativas:
  * Una tasa mal registrada afecta a los documentos emitidos con ella, y hay que corregirlos con notas.
  * El descuento es por documento. Si la norma lo pidiera por mes, haría falta acumular entre documentos, y esto no lo hace.
  * El simulador de reglas no consulta tasas: pide un valor supuesto para la unidad.
  * Las reglas de los pagos no admiten unidades ligadas.

## Confirmación
* `LinkedUnitTests` (conformidad): se emite con una tasa, se registra otra y el documento y su nota se recalculan igual; sin tasa solo falla quien la necesita;
  y las reglas de pagos distinguen la clase de la empresa.
* Casos dorados de la plantilla: `invoice-indexed-deduction`, `invoice-indexed-minimum`, `invoice-withholding-partial` e `invoice-withholding-full`.
* `LinkedUnitTaxTests` y `WithholdingTests`: reparto, varias correcciones, mínimos y reglas mal escritas.
* Los casos dorados de los países existentes no cambian.
