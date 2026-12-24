---
status: propuesto
date: 2026-12-23
---
# ADR-0030: Proveedor de documentos electrónicos por empresa

Desarrolla el [ADR-0009](0009-facturacion-electronica-co-proveedor.md) sobre el mecanismo del
[ADR-0028](0028-mecanismo-de-paquetes-de-localizacion.md).

## Contexto y problema
El ADR-0009 decidió transmitir por un proveedor tecnológico detrás de una interfaz genérica, pensando en uno solo para todos. Una empresa puede
llegar con su propio contrato y necesitar un proveedor distinto al de las demás.

Hoy no es posible: el paquete registra un único `IFiscalDocumentAdapter`, y sus operaciones de enviar, consultar y contingencia reciben el
ambiente pero no la empresa, así que no pueden saber qué proveedor ni qué credenciales usar.

No se busca repartir documentos entre proveedores ni pasar a otro cuando uno falla.

## Opciones consideradas
* **Un proveedor para todo el SaaS.** Lo más simple, pero deja fuera a la empresa que ya tiene contrato.
* **Proveedor por tenant.** Un tenant puede tener varias empresas, cada una con su identificación fiscal y su contrato.
* **Proveedor por serie de numeración**, con posible cambio ante fallas. Resuelve un problema que no tenemos y complica reintentos y consultas.
* **Proveedor por empresa** (elegida).

## Decisión
1. **Cada empresa tiene como máximo una conexión fiscal activa**: proveedor, ambiente (`FiscalEnvironment`), parámetros y credenciales. Vale para todos
   sus tipos de documento. Dos empresas del mismo tenant pueden usar proveedores distintos.
2. **Dos modalidades de contrato:**
   * *Predeterminada*: el contrato es del dueño del ERP y la empresa se da de alta en su cuenta. Las credenciales de esa cuenta son
     configuración secreta del despliegue; ningún tenant las ve ni se copian a sus datos.
   * *Propia*: la empresa trae su contrato y sus credenciales con uno de los proveedores integrados.
3. **Los proveedores los aporta el paquete de país.** Cada uno es una clase con un código estable que declara qué parámetros y credenciales pide; la
   pantalla de la empresa se arma con esa declaración. El núcleo solo conoce «conexión» y «proveedor», nunca uno concreto. Agregar un proveedor
   es desarrollo, no configuración.
4. **`IFiscalDocumentAdapter` sigue siendo uno por paquete** y elige al proveedor. Enviar, consultar, contingencia y anular reciben la conexión de
   la empresa en lugar del ambiente suelto. Ventas y compras no saben qué proveedor se usa.
5. **Cada transmisión guarda su conexión** y el identificador de seguimiento, fijados antes del primer envío. Consultas y reintentos usan esa
   conexión aunque la empresa haya cambiado de proveedor. Ante una respuesta perdida se consulta antes de reenviar.
6. **Cambiar de proveedor cierra la conexión vigente y abre otra.** La anterior no se borra mientras haya documentos que dependan de ella.
7. **El ERP conserva su copia** del documento transmitido, de la respuesta del organismo y del código único: el historial no depende de que siga vigente
   un contrato.
8. **Sin conexión no se transmite ni se finge.** El documento queda emitido, sin validar, y el motivo es visible. No se activa una conexión de
   producción incompleta o que no haya pasado una prueba.
9. **Credenciales**: cifradas con Data Protection y un propósito propio. La API nunca las devuelve, solo dice si están cargadas; tampoco van a logs,
   eventos ni auditoría.
10. **Administrar la conexión tiene permiso propio**, con alcance por empresa, y cada cambio queda en `audit.audit_log`.

La conexión y las transmisiones viven en el esquema `localization`, con `tenant_id`, RLS y filtro global como toda tabla de negocio. La llamada al
proveedor, incluida la prueba de conexión, la hace el worker, nunca la transacción de negocio (ADR-0005).

### Cómo se transmite
* Emitir un documento con estado fiscal publica `FiscalDocumentIssued`, aparte de `DocumentIssued`: un fallo al generar el PDF no detiene la
  transmisión, ni al revés.
* Antes de llamar al proveedor queda escrito que el documento **pudo haber llegado**. Mientras no se sepa el resultado se consulta, no se reenvía,
  y no se puede anular.
* El adaptador distingue «es seguro que no llegó» (se reintenta con espera creciente) de «no se supo la respuesta» (se consulta primero).
* Tras una hora sin poder transmitir, configurable, el documento pasa a contingencia y se sigue intentando.
* Una nota espera a que se acepte el documento que corrige, y solo se transmite en el mismo ambiente en que se aceptó. Si la empresa pasó del
  simulador a pruebas o a producción, la nota de una factura anterior falla (`localization.fiscal.reference_other_environment`): ese ambiente
  no conoce la factura.
* Lo aceptado no se vuelve a transmitir aunque cambie la conexión: un documento validado por el simulador nunca se convierte en real.
* Lo que quedó bloqueado por falta de conexión no sale solo al activar una: alguien lo reenvía. Así no se transmite por sorpresa lo viejo.
* El **proveedor simulado** pasa por el mismo camino. Solo se permite en desarrollo y en tenants marcados como de prueba desde su alta
  (`platform.tenant.is_test`); se comprueba al crear la conexión y otra vez en cada envío.

### Cómo se administra
* **Conexión fiscal** (`/admin/fiscal-connections`): se crea, se prueba, se activa y se cierra por empresa. El formulario pinta los campos que
  declara el proveedor; sus nombres y los de sus errores los traduce el paquete de país y viajan ya traducidos. Una empresa solo ve los proveedores
  y ambientes que puede usar.
* **Documentos electrónicos** (`/fiscal/documents`): la última transmisión de cada documento, con su motivo si no pasó. Desde el detalle se
  reenvía y se descarga lo enviado. El detalle de una venta muestra lo mismo.
* Los permisos (`localization.fiscal_connection.*` y `localization.fiscal_document.*`) exigen la funcionalidad `e_invoicing` del plan. La conexión
  se autoriza sobre toda la empresa; los documentos, por sucursal, y por eso cada transmisión guarda la suya. Las anteriores a ese cambio no la
  tienen: solo las ve quien tiene acceso a todo el tenant.
* Reenviar o probar una conexión solo le avisa al worker; la pantalla vuelve a leer hasta que haya resultado.
* Todo lo que pasó por el simulador lleva la marca «SIMULADO, SIN VALIDEZ FISCAL».

### Cómo se entrega
* Al aceptarse un documento se guarda, en la misma transacción, lo que devolvió el proveedor: código definitivo, texto del QR y archivo legal.
  También queda escrito que hay que entregarlo (`localization.fiscal_delivery`).
* Otro trabajo del worker rehace el PDF con el código y el QR, que reemplaza al de la emisión, y le envía al tercero el PDF y el archivo legal por
  correo. Va aparte de la transmisión: un conversor o un correo lentos no la detienen.
* El paquete de país dice qué documentos se entregan y si entregarlos cambia su estado fiscal (`IFiscalDocumentAdapter.DeliveryOf`).
* El correo va al contacto principal del tercero o, si no tiene correo, al primer contacto activo que lo tenga. Sin ninguno no se envía y se dice.
* **Solo una conexión de producción, en un tenant que no es de prueba, le escribe al tercero.** Todo lo demás va al buzón
  `Localization:Fiscal:TestMailbox`; si no está configurado, no se envía.
* Que el correo salió queda escrito antes de reflejarlo en el documento. Una caída del worker justo después de enviar puede repetir un correo; los
  repetidos llevan el mismo `Message-Id`. Las fallas del servidor se reintentan unas horas; una dirección rechazada, no.
* «Enviado» quiere decir que el servidor de correo lo recibió, no que el tercero lo leyera.
* La marca «SIMULADO, SIN VALIDEZ FISCAL» la pone el motor de PDF, no la plantilla: ninguna plantilla de un país o empresa puede omitirla.
* Enviarlo otra vez tiene permiso propio (`localization.fiscal_document.deliver`). Cada envío queda como constancia.
* Dos librerías nuevas, ambas con licencia MIT: **QRCoder** para el QR y **MailKit** para SMTP. El cliente SMTP de .NET no admite TLS implícito y
  Microsoft recomienda MailKit en su lugar.

## Consecuencias
* Positivas:
  * Una empresa con contrato propio entra sin cambiar ventas, compras ni el núcleo.
  * La mayoría no configura credenciales: usa el contrato predeterminado.
  * El mecanismo sirve a cualquier país con intermediarios autorizados.
* Negativas:
  * Cada proveedor integrado hay que probarlo y mantenerlo cuando cambien la norma o su API.
  * El ERP guarda credenciales de terceros: perder las llaves de Data Protection obliga a cargarlas de nuevo.
  * En la modalidad predeterminada, el dueño del ERP asume el costo por documento y una falla de su proveedor afecta a muchas empresas a la vez.
  * Si el proveedor de una empresa se cae, sus documentos esperan: no hay cambio automático a otro.
  * Cambia la firma de una interfaz pública. Era buen momento: solo la usaba la suite de conformidad y ningún adaptador transmitía de verdad.

## Alcance inicial
Conexión por empresa con el proveedor simulado. El primer proveedor real queda para una entrega posterior (decisión del 2026-12-24): falta su
documentación, y lo que hay que preguntarle está en [CO-pendientes](../localization/CO-pendientes.md). El segundo se integra cuando una empresa
concreta lo necesite.

## Pendiente
* Lo aceptado antes de existir la entrega no tiene QR ni archivo del proveedor. Solo hay documentos simulados en esa situación.
* Saber si el correo rebotó: hoy solo se sabe lo que el servidor rechaza al enviarlo.
* Elegir el proveedor predeterminado (análisis comercial y legal, abierto desde el ADR-0009).
* Decidir si el contrato propio se limita a ciertos planes o se cobra aparte (ADR-0012).
* `TODO-LEGAL`, por confirmar con la DIAN y el proveedor:
  * Quién firma: el proveedor con su certificado o la empresa con el suyo.
  * Qué pasa con un rango de numeración a medio usar cuando la empresa cambia de proveedor, y con lo emitido que aún no se había enviado.
  * Procedimiento de contingencia y tiempo de conservación de los documentos.

## Confirmación
Al implementarlo:
* Arquitectura: el núcleo no referencia ningún proveedor concreto.
* Conformidad: el simulado pasa por el mismo flujo con conexión; todo proveedor real tiene pruebas de contrato contra respuestas grabadas.
* Integración: dos empresas del mismo tenant transmiten cada una por su proveedor; tras cambiar de proveedor, lo ya enviado se consulta en el
  anterior; un reintento no transmite dos veces; aislamiento entre tenants y permiso denegado.
* Seguridad: ninguna respuesta de la API, log, evento o registro de auditoría contiene una credencial.
