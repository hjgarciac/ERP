# ADR-0023: PDF de documentos con plantillas HTML, Gotenberg y almacenamiento S3

Estado: propuesto (P19).

## Contexto
Cada documento emitido necesita su representación impresa, generada en segundo plano y guardada en almacenamiento de
objetos. El prompt sugería QuestPDF con licencia Community "si califica". CLAUDE.md prohíbe dependencias con licencia
comercial sin ADR.

## Opciones consideradas
* **QuestPDF**: API C# cómoda, pero su licencia Community no es de código abierto (OSI) y obliga a licencia comercial por
  encima de un umbral de ingresos del cliente que usa el software. En un SaaS multi-tenant eso no se puede garantizar.
* **HTML + Chromium (Gotenberg)**: plantillas HTML/CSS editables por el paquete de país o el tenant; Gotenberg (MIT) corre
  como contenedor aparte y convierte con Chromium.
* **PdfSharp/MigraDoc (MIT)**: sin dependencias externas, pero el diseño se programa en C# y no lo puede ajustar alguien
  que solo sabe HTML.

## Decisión
HTML + Gotenberg:
1. **Plantillas Liquid con Fluid.Core** (MIT): seguras (sin acceso a .NET, el modelo es solo diccionarios y listas), con
   filtros `t` (traducciones del idioma) y `amount` (decimales de la moneda; separadores desde las traducciones, porque los
   hosts corren con globalización invariante). La plantilla genérica va incrustada; `IDocumentTemplateProvider` permite
   reemplazarla por tipo y `IDocumentPrintDataSource` agregar datos de otros módulos.
2. **Generación en Erp.Worker** al recibir `DocumentIssued` (`DocumentPdfHandler`), nunca en la transacción de emisión.
   Idempotente: si el documento ya tiene PDF no hace nada. Si falla, Wolverine reintenta.
3. **Almacenamiento S3** con `AWSSDK.S3` (Apache-2.0): MinIO en local (`deploy/local/compose.yaml`, bucket creado por
   `minio-init`), cualquier S3 compatible en la nube. Clave `tenants/{tenant}/{esquema}/{tipo}/{aaaa/mm}/{id}.pdf` para
   retención y permisos por prefijo. El documento guarda la clave y la fecha (columnas permitidas tras emitir).

## Consecuencias
* Positivas: sin licencias comerciales; diseño en HTML/CSS; el contenedor de conversión escala aparte del worker.
* Negativas: un servicio más que operar (Gotenberg, ~1 GB de imagen con Chromium); la conversión es una llamada HTTP.
* Pendiente: prueba de extremo a extremo con Gotenberg y MinIO reales (las automáticas usan dobles); endpoint de descarga
  con URL firmada.

## Confirmación
`DocumentRenderingTests` (plantilla, traducciones, decimales; generación única, clave por tenant y marca en el documento).
