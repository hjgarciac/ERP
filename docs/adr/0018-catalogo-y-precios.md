---
status: propuesto
date: 2026-12-13
---
# ADR-0018: Catálogo, unidades de medida y precios

## Contexto
Un producto se compra por caja, se guarda por unidad y se vende de las dos formas, o se pesa. Las existencias y los costos solo
cuadran si toda cantidad se lleva a una misma unidad sin perder nada por el camino. Los precios cambian con el tiempo, y un
documento debe poder explicarse con el que regía en su fecha.

## Decisión
- **Una unidad base por producto**, que no cambia, igual que su tipo. Las alternas (`product_uom`) dicen cuántas unidades base
  contienen y para qué se usan: compra, venta o existencias.
- **Las unidades estándar viven en el código** y cada tenant agrega las suyas (`uom`). Entre dos de una misma categoría con factor
  conocido la equivalencia es fija (12 por docena); la de una caja o una bolsa, o entre categorías, la dice cada producto.
- **Una conversión que perdería cantidad se rechaza, no se redondea.** 0,3 cajas de 12 son 3,6 unidades: error. Solo se ajusta lo que
  falta porque el factor no cabe en 10 decimales (12 × 0,0833333333 = 1 caja). Un factor con el que una sola unidad alterna ya no
  se puede expresar en la base tampoco se guarda.
- **Una variante es un producto** (`products.parent_id`) con SKU, códigos de barras, precios y existencias propios. Hereda lo demás, que
  se copia al guardar el principal. Todas llevan los mismos atributos y ninguna combinación se repite.
- **Un kit es una lista de componentes** con su cantidad, sin kits dentro de kits. Explotarlo al vender llega en P20.
- **Lotes, series y vencimiento no cambian con existencias.** Lo pregunta `IProductStock`, de `Inventory.Contracts`; hasta que exista el
  módulo, ninguna.
- **Costeo por promedio.** PEPS está en el enum y en la columna, pero se rechaza hasta que Inventario lo calcule.
- **La categoría fiscal es una clave** que definen los paquetes de país (`AddProductTaxCategories`): el núcleo no conoce impuestos.
- **Un precio no se edita**: se registra otro, que cierra el día antes al que no tenía fin; se cambia su fin, o se anula y queda en el
  historial. Dos de la misma lista, producto, unidad y escala nunca comparten fechas.
- **Resolución**: la lista del cliente y, si no lo trae, la predeterminada de la moneda. Dentro de una lista, en este orden: variante en
  la unidad pedida, variante en la base × factor, producto principal en la unidad pedida y producto principal en la base × factor; en
  cada paso, la mayor escala que alcanza la cantidad. Sin precio hay un error, nunca cero.
- **Ver y fijar precios son permisos aparte** de los de productos.

## Consecuencias
- El precio resuelto no se redondea a los decimales de la moneda: lo hace el documento, con su política.
- De un precio por caja no se deduce el de una unidad: venderla suelta suele costar distinto.
- El catálogo bloquea la familia del producto al comprobar las existencias, pero ese bloqueo no alcanza a un movimiento simultáneo:
  **Inventario tendrá que coordinar** su primera entrada con el cambio de lotes o series.
- Como en terceros, con RLS la búsqueda por texto no usa el índice trigram salvo que se marque `LIKE` como `LEAKPROOF` (ADR-0017).
- Las categorías `sample.*` son de ejemplo y solo se activan en Development.

## Confirmación
`tests/Erp.UnitTests/Catalog` y `tests/Erp.IntegrationTests/Catalog`: 1 caja = 12 unidades, 0,5 kg en pesables, precio por fecha y
escala, lista del cliente, lotes con existencias, concurrencia, permisos y aislamiento entre tenants.
