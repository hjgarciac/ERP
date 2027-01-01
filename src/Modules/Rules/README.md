# Módulo Rules

Guarda, versiona y publica los conjuntos de reglas que evalúa el motor `Erp.Rules`. Las decisiones y su porqué están en
[ADR-0014](../../../docs/adr/0014-motor-de-reglas.md); aquí, cómo se usa.

## Usarlo desde otro módulo

Se referencian `Erp.Rules` y `Erp.Modules.Rules.Contracts`.

**1. Declarar el tipo de reglas:** con qué datos se escriben las condiciones y qué devuelve cada regla.

```csharp
public static readonly RuleDefinition Discounts = new(
    "sales.discounts",                                            // empieza por el nombre del módulo
    [
        new RuleField("document.total", RuleValueKind.Number),
        new RuleField("party.kind", RuleValueKind.Text) { Options = ["company", "person"] },
    ],
    [new RuleField("percent", RuleValueKind.Number) { Required = true }]);

services.AddRuleDefinitions("sales", Discounts);                  // en RegisterServices
```

**2. Evaluar** con `IRuleEvaluator`:

```csharp
var context = RuleContext.Create(Discounts, new Dictionary<string, RuleValue>
{
    ["document.total"] = RuleValue.From(1500m),
    ["party.kind"] = RuleValue.From("company"),
});
if (context.IsFailure)
{
    return Result.Failure<decimal>(context.Error);
}

var evaluation = await rules.EvaluateAsync("discounts", context.Value, documentDate, cancellationToken);
if (evaluation.IsFailure)
{
    return Result.Failure<decimal>(evaluation.Error);             // p. ej. RuleEvaluationErrors.NotPublished
}

return Result.Success(evaluation.Value.Applied.Sum(rule => rule.Outcome["percent"].Number));
```

El motor solo dice qué reglas se aplican; las cuentas y el redondeo son del módulo. Cada regla aplicada trae `Condition`, el
porqué.

**3. Guardar en el documento** `RuleSetId`, `RuleSetVersion` y la fecha. Para recalcularlo igual años después:
`EvaluateVersionAsync(ruleSetId, ...)`.

**4. Traducir** en `web/src/shared/i18n/locales/*/rules.json` el nombre del tipo, de sus atributos, opciones y campos del
resultado (`rules.sample` sirve de modelo).

## Condiciones

El editor de la web las escribe; en JSON son así:

```json
{ "op": "and", "conditions": [
  { "op": "gte", "attribute": "document.total", "value": { "units": "27", "of": "REFERENCE" } },
  { "op": "not", "condition": { "op": "eq", "attribute": "party.kind", "value": "person" } } ] }
```

| Operador | Forma |
|----------|-------|
| `and`, `or` | `conditions`: una o más |
| `not` | `condition` |
| `exists` | `attribute` |
| `eq`, `neq`, `gt`, `gte`, `lt`, `lte` | `attribute`, `value` |
| `between` | `attribute`, `from`, `to` (incluidos) |
| `in`, `not_in` | `attribute`, `values` |

- Los números se mandan como texto: un navegador los redondearía. La API los devuelve así.
- Con un atributo ausente toda comparación es falsa, también `neq` y `not_in`; y el `not` de una comparación, cierto.
- `{ "units", "of" }` es una cantidad de una **unidad de valor**: un importe de referencia que cambia con el tiempo. Al publicar
  se copia a la versión, así que un valor nuevo exige publicar de nuevo los conjuntos que la usan.
- Una unidad puede estar **ligada a una tasa de cambio** ([ADR-0039](../../../docs/adr/0039-unidades-ligadas-a-una-tasa-y-descuento-de-la-base.md)). La
  versión copia el vínculo y quien evalúa pone el valor: si falta, la respuesta es `rules.value_unit.rate_missing` con la unidad; se busca con
  `FindUnitAsync`, se pasa con `RuleContext.WithUnitValues` y se guarda en el documento. Solo la admiten las definiciones con `AllowsLinkedUnits`.
- Un campo del resultado puede estar en una unidad de valor: `RuleField.UnitField` dice qué otro campo la nombra, y el motor entrega el importe ya
  multiplicado.

## Publicar

Borrador → simular → publicar con un motivo. Rige la última versión publicada, sin reiniciar nada, y no se puede cambiar:
para corregirla se crea otro borrador.

| Permiso | Para |
|---------|------|
| `rules.sets.read` | Ver y simular |
| `rules.sets.manage` | Editar borradores y unidades de valor |
| `rules.sets.publish` | Publicar |

En Development existe el tipo `rules.sample` (`Rules:SampleDefinition`) para probar la pantalla `/admin/rules`.
