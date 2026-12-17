# ADR-0022: Base común de documentos comerciales

Estado: propuesto (P19).

## Contexto
Ventas, compras, cartera e inventario emiten documentos con la misma forma: encabezado, líneas, impuestos, totales,
consecutivo, tasa de cambio y estados. CLAUDE.md exige que un documento emitido sea inmutable, que el consecutivo se tome
con `UPDATE ... RETURNING` al emitir, que la versión de reglas usada quede guardada y que no haya llamados externos dentro
de la transacción. La sección 10 del plan agrega los casos borde: escenario bimonetario, tasa corregida que no altera
emitidos, anulación frente a nota crédito según el estado fiscal, devoluciones parciales con la misma versión de reglas y la
última unidad disputada entre dos documentos.

## Decisiones
1. **Building block `Erp.Documents`**, no módulo. Trae el modelo (`Document`, `DocumentLine`, `DocumentLineTax`,
   `DocumentTax`, `DocumentLink`), el mapeo (`ApplyDocumentModel`) y la migración común (`AddDocumentGuards`), pero **cada
   módulo crea las tablas en su propio esquema** (`sales.document`, `purchasing.document`...) con su DbContext (regla 2).
   No hay JOIN entre esquemas: el motor (`DocumentEngine<TContext>`) trabaja sobre el DbContext del módulo.
2. **Puertos en lugar de Contracts.** Un building block no puede referenciar módulos (prueba
   `Building_blocks_do_not_depend_on_modules`). El motor define `IDocumentNumbering` y `IBranchCalendar` (los implementa
   Organización), `IDocumentCurrencies` (Monedas), `IDocumentRuleEvaluator` (Reglas) e `IDocumentEffect` (los registra el
   módulo dueño del tipo de documento usando Contracts de inventario, cartera...).
3. **Tipos de documento configurables.** `AddDocumentType(modulo, codigo, builder)` declara el tipo; dos pistas de estado:
   ciclo de vida (`draft → issued → voided`, la anulación exige motivo) y fiscal (`none`, que el paquete de país amplía
   con `IDocumentTypeConfigurator`: estados, transiciones y la que corre al emitir). Las transiciones tienen guardas
   síncronas y asíncronas (`IDocumentTransitionGuard`) y publican `DocumentStatusChanged`. Ninguna transición vuelve a
   borrador: un emitido se corrige con otro documento.
4. **Cálculo en pipeline** (`IDocumentCalculationStep` ordenados: precios 100, descuentos 200, impuestos 300, redondeo
   400). Un módulo o país agrega pasos entre ellos. Los importes se llevan exactos y solo el paso de redondeo redondea.
5. **Impuestos como punto de extensión** (`ITaxCalculator`). La implementación genérica evalúa el conjunto de reglas
   `taxes` (definición `documents.taxes`) por línea; cada regla aplicada es un impuesto o retención con su tarifa y valor
   fijo por unidad. Todas las líneas usan la misma versión, que el documento guarda (`tax_rule_set_id/version`).
   Recalcular un emitido usa esa versión; la emisión recalcula con la vigente en su fecha (así el pedido muestra impuestos
   estimados y la factura los definitivos). Sin reglas publicadas no hay impuestos.
6. **Redondeo por moneda** (`RoundingPolicy`: decimales y modo de la moneda; por línea o por documento según el tipo;
   incremento de caja opcional). La diferencia entre el total y la suma de las líneas (redondeo por documento, precios con
   impuesto incluido, caja) va a una **línea técnica** `RoundingAdjustment`. Invariante probada: suma de líneas = total.
7. **Emisión atómica en dos tiempos.** Antes de la transacción: validar, guardas, elegir serie, fijar tasa (y la de
   referencia), calcular y preparar efectos. Dentro de una transacción: guardar el cálculo aún como borrador, bloquear y
   comprobar los documentos de origen de los vínculos (`FOR UPDATE`), aplicar efectos, tomar el consecutivo al final
   (bloquea la serie lo menos posible), marcar emitido y publicar `DocumentIssued` por outbox. Cualquier falla revierte
   todo, consecutivo incluido: no hay huecos.
8. **Inmutabilidad en dos capas.** El dominio rechaza cambios si `issued_at` existe (`documents.not_editable`) y triggers
   de PostgreSQL rechazan UPDATE/DELETE del encabezado salvo estado, motivo, anulación y PDF, y cualquier escritura en
   líneas, impuestos y vínculos de un emitido (SQLSTATE `P0001`).
9. **`document_link`** (origen → destino por línea, con cantidad base y tipo: facturar, cumplir, devolver, convertir).
   Lo pendiente es lo pedido menos lo vinculado por destinos emitidos y no anulados.

## Consecuencias
* Positivas: un módulo nuevo de documentos solo declara su esquema, tipos y efectos; las reglas difíciles (consecutivo,
  inmutabilidad, redondeo, versión de reglas) están probadas una vez.
* Negativas: la tabla de cada módulo repite columnas; un cambio del modelo exige migración en cada módulo que lo usa.
  Los tipos que numera Organización se declaran aparte (`AddDocumentTypes`) porque el building block no puede verlo.
* Pendiente: reverso de efectos al anular (P21), efectos de cartera (P23), endpoints por módulo.

## Confirmación
Pruebas unitarias (`tests/Erp.UnitTests/Documents`) e integración con PostgreSQL real (`DocumentIssueTests`: emisión
atómica, inmutabilidad en dominio y base, falla a mitad que revierte existencias y consecutivo, recálculo con la misma
versión, vínculos, aislamiento entre tenants). Prueba de arquitectura de dependencias de building blocks.
