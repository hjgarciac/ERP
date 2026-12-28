# Reports (reportes operativos)

Ver [ADR-0032](../../../docs/adr/0032-reportes-operativos.md).

- `Erp.Modules.Reports.Contracts`: `IReportSummaries`, para rehacer los resúmenes de un tenant (lo usa `Erp.Seeder`).
- `Erp.Modules.Reports`: el tablero y los reportes de ventas, cartera por edades, cuentas por pagar, existencias valorizadas, movimientos por tipo,
  rotación, reposición, documentos fiscales por estado y comisiones (`/api/v1/reports/...`). El kardex y los mínimos y máximos son de
  [Inventory](../Inventory/README.md).

Ventas, existencias, movimientos y rotación salen de los resúmenes diarios del esquema `reports`. Los suma `Erp.Worker` (`Reports:Summaries`): sin él
corriendo, los reportes no avanzan y dicen "Datos al…". Lo demás se pregunta al módulo dueño.

Para agregar un reporte:
1. La consulta va en el módulo dueño de los datos, detrás de una interfaz de sus Contracts, con `IReportConnectionFactory` y `ReportQuery<T>`. La misma
   consulta sirve para la página y para la exportación.
2. En `ReportQueries` se resuelve el alcance del usuario y se ponen los nombres.
3. Se expone en `ReportsEndpoints`, se registra su `IExportSource` y se añade a `ReportPerformanceTests`.

Para usar una réplica se registra su cadena en el shard; ver `ReportReads` para los tiempos máximos.
