---
status: propuesto
date: 2026-12-25
---

# ADR-0032: Reportes operativos con réplica de lectura y resúmenes diarios

## Contexto y problema
Los reportes suman años de documentos. Hacerlo sobre la base donde se vende frena las ventas y tarda más con cada mes que pasa. ¿Cómo responder en
menos de 3 segundos con 2 millones de líneas sin que un módulo consulte las tablas de otro ni mostrar cifras viejas como si fueran actuales?

## Factores de decisión
* Un reporte pesado no debe afectar a quien está facturando.
* Las cifras deben cuadrar con los documentos aunque un mensaje llegue tarde, repetido o en desorden.
* Prohibido el JOIN entre esquemas de módulos ([ADR-0001](0001-monolito-modular.md)).
* Si los datos van retrasados, el usuario debe saberlo.

## Opciones consideradas
* Consultar siempre los documentos.
* Vistas materializadas que se refrescan cada cierto tiempo.
* Sumar cada evento a un acumulado.
* Resúmenes diarios que se recalculan por día entero, avisados por eventos.

## Decisión
Opción elegida: "Resúmenes diarios que se recalculan por día entero, avisados por eventos", porque el resultado no depende de cuántos avisos llegaron
ni en qué orden, y corregir un día es volver a sumarlo.

**Réplica de lectura**
* Cada shard puede registrar una cadena de lectura, cifrada como la principal. Sin ella se lee de la misma base, que es lo que pasa en local.
* `IReportConnectionFactory` abre una transacción de solo lectura con el tenant puesto (RLS), un solo instante para todas sus consultas y un tiempo
  máximo que cancela PostgreSQL (`ReportReads`: 20 s en pantalla, 15 min al exportar).
* Si la réplica no responde, el reporte falla. No se pasa solo a la principal: la carga de los reportes caería sobre las ventas en el peor momento.

**Resúmenes**
* Ventas e inventario publican qué día cambió (`SalesDayChanged`, `StockDaysChanged`) por el outbox.
* El worker solo anota el día en `reports.pending_day`. Cada 15 segundos vuelve a sumar los días anotados, pidiéndolos al módulo dueño por sus
  Contracts, y reemplaza lo que había. Una marca que cambió mientras se sumaba queda pendiente para la siguiente pasada.
* La primera vez encola todo el histórico. Mientras tanto la respuesta trae `building: true` y la pantalla avisa que está incompleta.
* `reports.stock_daily` guarda una fila por cada cambio de saldo, con el día hasta el que vale, y no una por producto y día.
* Esa fila lleva además acumulados desde el principio: existencias por día y lo vendido. La rotación resta dos de ellos por producto y almacén, en vez
  de recorrer el periodo.
* La cartera, los mínimos y los documentos fiscales no se resumen: cada módulo los responde al momento desde sus tablas.

**Datos al…**
* La respuesta trae `dataAsOf` solo si hay retraso: la réplica pasa de 60 segundos, un día lleva más de 2 minutos pendiente o el worker lleva más de
  15 minutos sin dar señales. Es la hora más antigua de las tres.

**Reposición**
* El mínimo y el máximo se definen por producto y almacén, en la unidad base.
* Se sugiere pedir solo si lo disponible, más lo que viene en camino y lo pedido a proveedores, no llega al mínimo. Entonces se pide hasta el máximo o,
  si no hay, hasta el mínimo.

## Consecuencias
* Positivas:
  * El tiempo de un reporte depende de los días y productos, no de cuántas líneas se vendieron.
  * `IReportSummaries.RebuildAsync` rehace los resúmenes de un tenant desde cero.
* Negativas:
  * Una venta tarda unos segundos en verse en los reportes.
  * Las ventas por producto no se pueden filtrar por cliente ni por vendedor: ese cruce no se guarda. Hacerlo multiplicaría las filas.
  * El histórico de un tenant grande tarda minutos en resumirse la primera vez.
  * Con una réplica sin actividad en la principal se avisa de un retraso que no existe: PostgreSQL solo dice la hora de la última transacción aplicada.
* El disparador que protege los documentos emitidos recorre todos los documentos del tenant por cada línea si PostgreSQL aún no tiene estadísticas de la
  tabla. En una carga masiva hay que ejecutar `ANALYZE` después del primer lote, como hace `Erp.Seeder`.

## Confirmación
* `SalesReportsTests`, `StockReportsTests`: las cifras cuadran con los documentos, también con anulaciones, notas y avisos repetidos.
* `ReportAccessTests`: permisos, alcance por sucursal y almacén, y aislamiento entre tenants.
* `ReportPerformanceTests`: cada reporte en menos de 3 segundos. En CI, con 40.000 líneas; con `ERP_SEED_LINES=2000000`, el objetivo completo.

Medición del 2026-12-26 con 2.001.840 líneas, 500.000 documentos y 2.533.016 movimientos en dos años (5.000 productos, 4 almacenes), sobre todo el
histórico. Portátil de 4 núcleos con PostgreSQL 17 en Docker; la peor de tres peticiones completas a la Api:

| Reporte | Peor tiempo |
|---|---|
| Tablero | 1,14 s |
| Ventas por día, mes, vendedor o cliente | 0,47 s |
| Ventas por producto | 0,87 s |
| Cartera por edades / cuentas por pagar | 0,57 s / 0,23 s |
| Existencias valorizadas | 0,60 s |
| Movimientos por tipo | 1,16 s |
| Rotación | 1,01 s |
| Reposición (bajo mínimo / sobre máximo) | 0,25 s |
| Documentos fiscales por estado | 0,49 s |
| Kardex | 0,15 s |

La primera versión de la rotación recorría todo el periodo y tardaba hasta 3,9 s: de ahí los acumulados de `stock_daily`. Resumir ese histórico desde
cero tomó 17 minutos.
