---
status: propuesto
date: 2026-12-25
---

# ADR-0031: Calendario, reportes legales, impresión y conservación como datos del paquete

## Contexto y problema
Un país cambia cada año sus plazos, los formatos de sus reportes y lo que exige en un documento impreso. Si cada cambio pide programar y
desplegar, el ERP llega tarde. ¿Qué parte de eso puede ser un archivo del paquete y qué parte tiene que ser código?

## Factores de decisión
* El contador o el dueño del ERP deben poder cargar un formato o un plazo sin tocar C#.
* El núcleo no menciona ningún país ([ADR-0008](0008-paquetes-localizacion-pais.md)).
* Presentar un formato derogado o con un código equivocado es peor que no tener el archivo.

## Opciones consideradas
* Una clase por reporte y por año en cada paquete.
* Datos en el paquete y un motor común en el núcleo.
* Plantillas de reporte que edita cada empresa.

## Decisión
Opción elegida: "Datos en el paquete y un motor común en el núcleo", porque un formato nuevo es un archivo y todos los países comparten el
mismo cálculo. Son cuatro archivos opcionales, que se validan al arrancar:

* **`fiscal-calendar.json`**: vencimientos por obligación y periodo, según la última o las dos últimas cifras de la identificación, y a qué
  empresas obliga según sus datos fiscales.
  * `Erp.Worker` avisa con los días de anticipación de `Localization:FiscalCalendar:DaysBefore`. Cada aviso sale una sola vez: publica
    `FiscalDeadlineApproaching` y lo anota en `localization.fiscal_deadline_alert` en la misma transacción.
  * Sin identificación numérica se usa la fecha más temprana.
* **`report-formats.json`**: columnas de cada formato, con su versión y su año. Lo escribe `SeededLegalReport`; el paquete solo declara el
  código y si es anual.
  * Un reporte anual exige el formato **de ese año**: nunca usa el del anterior.
  * Un dato sin código oficial detiene el reporte y dice en qué documento está.
  * Los importes van en la moneda de la empresa, con la tasa de cada documento, y se redondean una sola vez, al final.
* **`print-fields.json`**: qué dato del país se imprime, en qué documentos y en qué lugar. El diseño es una plantilla Liquid del paquete;
  `templates/_nombre.liquid` es un trozo que se comparte con `{% include "_nombre" %}`.
* **`retention.json`**: años de conservación por tipo de documento. Se cuentan desde el cierre del año del documento. Lo que no esté
  definido no se archiva ni se borra (`IDocumentRetention`).

El PDF sigue saliendo de HTML con Gotenberg. El encargo pedía QuestPDF; se confirmó el [ADR-0023](0023-pdf-de-documentos.md) el 2026-12-25.

## Consecuencias
* Positivas:
  * Cargar los plazos o los formatos de un año es editar un JSON y sus traducciones.
  * Un reporte que no cabe en columnas (XML, por ejemplo) se sigue pudiendo programar con `ILegalReport`.
* Negativas:
  * Cambiar un dato pide publicar una versión del paquete: una empresa no puede tener su propio formato.
  * El reporte se arma dentro de la petición, con todos los documentos del periodo en memoria. Con volúmenes grandes habrá que pasarlo a un
    trabajo del worker, como las exportaciones ([ADR-0021](0021-importacion-exportacion.md)).
  * Nadie consume todavía `FiscalDeadlineApproaching`: el aviso queda en el log y resaltado en la pantalla. Faltan las notificaciones, igual
    que en las alertas de numeración.
  * No se registra si una obligación ya se cumplió.

## Confirmación
* `FiscalSeedsTests` y `ColombiaComplianceTests`: validación de los datos, cálculo de un año, plazos por dígito.
* `ColombianComplianceTests` (conformidad): exportación con documentos emitidos, permisos, aislamiento, impresión, conservación y avisos sin
  repetir con dos workers.
* `ColombianRateTests`: la tasa del día se guarda y es la que usa una factura en dólares.
