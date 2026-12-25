# ADR-0023: PDF de documentos con plantillas HTML, Gotenberg y almacenamiento S3

Estado: propuesto (P19).

## Contexto
Cada documento emitido necesita su representación impresa, generada en segundo plano y guardada en almacenamiento de
objetos. El prompt sugería QuestPDF con licencia Community "si califica". CLAUDE.md prohíbe dependencias con licencia
comercial sin ADR.

## Opciones consideradas
* **QuestPDF**: API C# cómoda, pero su licencia Community no es de código abierto (OSI) y obliga a licencia comercial por
  encima de un umbral de ingresos del cliente que usa el software. En un SaaS multi-tenant eso no se puede garantizar.
  * Revisado el 2026-12-25: hoy el umbral (USD 1 millón al año) es el de la empresa dueña del software, y un SaaS puede usarla. El motivo de
    la licencia pesa menos, pero se mantiene Gotenberg: las plantillas siguen siendo HTML que edita el paquete de país.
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
   `minio-init`), cualquier S3 compatible en la nube. MinIO dejó de publicar imágenes de contenedor (desde finales de 2025
   distribuye la edición comunitaria solo como código fuente): local y pruebas usan la compilación de Chainguard
   (`cgr.dev/chainguard/minio`) fijada por digest. El código solo habla S3, así que se puede cambiar por otro servidor
   compatible sin tocarlo. Clave `tenants/{tenant}/{esquema}/{tipo}/{aaaa/mm}/{id}.pdf` para
   retención y permisos por prefijo. El documento guarda la clave y la fecha (columnas permitidas tras emitir).

## Consecuencias
* Positivas: sin licencias comerciales; diseño en HTML/CSS; el contenedor de conversión escala aparte del worker.
* Negativas: un servicio más que operar (Gotenberg, ~1 GB de imagen con Chromium); la conversión es una llamada HTTP.
* Los documentos electrónicos se descargan por `GET /api/v1/localization/fiscal/documents/{id}/pdf` (ADR-0030): Erp.Api lee el archivo y lo entrega
  después de comprobar el permiso, así que también necesita `Documents:Storage`. Pendiente: la descarga de los demás documentos.

## Confirmación
`DocumentRenderingTests` (plantilla, traducciones, separadores; generación única, clave por tenant y marca en el documento)
y `DocumentPdfEndToEndTests`: emite un documento, el handler del worker lo convierte con Gotenberg real y lo guarda en MinIO
real (contenedores con las mismas imágenes del compose); una segunda entrega del mensaje no genera otro archivo.
