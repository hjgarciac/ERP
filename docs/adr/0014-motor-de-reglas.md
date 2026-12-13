---
status: propuesto
date: 2026-12-12
---
# ADR-0014: Motor de reglas

## Contexto
Impuestos, aprobaciones, numeración y stock negativo dependen de reglas que cambian por país, empresa y fecha. Deben
editarse sin desplegar, y un documento ya emitido debe poder recalcularse igual años después.

## Decisión
- **Motor puro en `Erp.Rules`**, sin EF Core, ASP.NET ni conceptos de país. Los conjuntos los guarda el módulo
  `Rules` (esquema `rules`).
- **Cada módulo declara en código un `RuleDefinition`**: atributos que pueden usar las condiciones y campos del resultado.
  Los conjuntos de reglas son datos.
- **Condiciones declarativas en JSON**, no código ni expresiones de texto: se validan al guardar, se editan con un formulario
  y no ejecutan nada ajeno. El formato está en `RuleConditionJson`.
- **Valida un lector propio, no una librería de JSON Schema.** Hace falta igual para el tipo de cada atributo, y dice en qué
  condición está el error. El JSON Schema se genera de la definición para editores y autores de paquetes.
- **Orden fijo**: prioridad de menor a mayor y, si empatan, código. Una regla excluyente se aplica y detiene la evaluación;
  las acumulativas anteriores se conservan.
- **Vigencia por fecha (`date`)**, con el primer y el último día incluidos.
- **Un atributo ausente hace falsa toda comparación**, también `neq` y `not_in`. Para preguntar por la ausencia está `exists`.
  Ojo: `not` de una comparación con un atributo ausente sí se cumple.
- **Las unidades de valor van dentro de la versión.** Si se leyeran aparte, corregir una cambiaría documentos ya calculados.
- **Una fila por versión** (`rule_set`), un solo borrador por conjunto, y rige la última publicada. Lo publicado es
  inmutable: lo impiden el dominio y un trigger, también frente a SQL directo.
- **Editar una regla cambia la versión de fila del conjunto**, así que publicar mientras otro edita da un conflicto en vez
  de publicar reglas que nadie validó juntas.
- **Una unidad sin valor para la fecha es un error**, no un «no se cumple»: la regla podría aplicarse o dejar de aplicarse
  sin que nadie lo note.

## Uso en un módulo
- `CompiledRuleSet.Compile(version)` una vez por versión; el resultado es inmutable y se comparte entre hilos.
- `RuleContext.Create(definición, valores)` y `rules.Evaluate(contexto, fecha)`. El documento guarda `RuleSetId` y
  `RuleSetVersion`. Con `explain: true` devuelve también las reglas que no se aplicaron y por qué.
- `RuleSimulator.Compare(borrador, publicada, casos)` antes de publicar.

## Consecuencias
- A una definición en uso solo se le añaden campos opcionales; quitar uno, cambiar su tipo o hacerlo obligatorio rompería
  versiones ya publicadas.
- Cargar el valor de una unidad para un año nuevo exige publicar otra versión de los conjuntos que la usan.
- El motor no calcula ni redondea importes: devuelve el resultado de la regla y quien la usa hace la cuenta.
- No hay atributos con varios valores; si un módulo los necesita, se ampliará el motor.

## Confirmación
Pruebas de aislamiento, inmutabilidad y concurrencia en `tests/Erp.IntegrationTests/Rules`.
Pruebas de propiedades (FsCheck) en `tests/Erp.UnitTests/Rules` y prueba de arquitectura de que `Erp.Rules` no depende de
EF Core ni de ASP.NET.
