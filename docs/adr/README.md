# docs/adr

Architecture Decision Records en formato MADR. Plantilla: [template.md](template.md).

- Numeración secuencial de 4 dígitos: `NNNN-titulo-en-kebab-case.md`.
- Un ADR aceptado no se edita: se reemplaza con uno nuevo que lo marque como "Reemplazado por ADR-XXXX".
- Cambiar el stack de CLAUDE.md exige un ADR.

| ADR | Título | Estado |
|-----|--------|--------|
| [0001](0001-monolito-modular.md) | Monolito modular | Aceptado |
| [0002](0002-dotnet-10-efcore-dapper.md) | .NET 10 + EF Core + Dapper | Aceptado |
| [0003](0003-postgresql-unica-base.md) | PostgreSQL como única base | Aceptado |
| [0004](0004-multi-tenant-hibrido.md) | Multi-tenant híbrido (compartida con RLS + dedicada) | Aceptado |
| [0005](0005-wolverine-outbox-rabbitmq.md) | Wolverine + outbox + RabbitMQ | Aceptado |
| [0006](0006-keycloak-identidad.md) | Keycloak como proveedor de identidad | Aceptado |
| [0007](0007-react-typescript-vite.md) | React + TypeScript + Vite | Aceptado |
| [0008](0008-paquetes-localizacion-pais.md) | Paquetes de localización por país | Aceptado |
| [0009](0009-facturacion-electronica-co-proveedor.md) | Facturación electrónica Colombia vía proveedor tecnológico | Aceptado |
| [0010](0010-contabilidad-exportacion-mvp.md) | Contabilidad: exportación en MVP, asientos en fase 2 | Aceptado |
| [0011](0011-autorizacion-roles-alcance.md) | Roles, alcance y segregación de funciones | Propuesto |
| [0012](0012-licenciamiento-flags-parametros.md) | Planes, medición de uso, feature flags y parámetros | Propuesto |
| [0013](0013-menu-dinamico.md) | Menú dinámico por usuario | Propuesto |
| [0014](0014-motor-de-reglas.md) | Motor de reglas | Propuesto |
| [0015](0015-monedas-y-tasas.md) | Monedas y tasas de cambio | Propuesto |
| [0016](0016-organizacion-y-numeracion.md) | Empresas, sucursales, almacenes y numeración | Propuesto |
| [0017](0017-terceros.md) | Maestro único de terceros | Propuesto |
| [0018](0018-catalogo-y-precios.md) | Catálogo, unidades de medida y precios | Propuesto |
| [0019](0019-inventario.md) | Movimientos, saldos y reservas de inventario | Propuesto |
| [0020](0020-costeo-kardex-y-cierres.md) | Costo promedio, kardex, documentos de inventario y cierre de periodo | Propuesto |
| [0021](0021-importacion-exportacion.md) | Importación y exportación de archivos | Aceptado |
| [0022](0022-documentos-comerciales.md) | Base común de documentos comerciales | Propuesto |
| [0023](0023-pdf-de-documentos.md) | PDF de documentos con plantillas HTML, Gotenberg y S3 | Propuesto |
| [0024](0024-ventas.md) | Ventas sobre el motor de documentos | Propuesto |
| [0025](0025-notas-devoluciones-y-anulacion.md) | Notas crédito y débito, devoluciones y anulación de ventas | Propuesto |
| [0026](0026-compras.md) | Compras sobre el motor de documentos | Propuesto |
| [0027](0027-cartera-y-cuentas-por-pagar.md) | Cartera, cuentas por pagar, diferencia en cambio y exportación contable | Propuesto |
| [0028](0028-mecanismo-de-paquetes-de-localizacion.md) | Mecanismo de paquetes de localización | Propuesto |
| [0029](0029-paquete-colombia.md) | Paquete de Colombia y lo que exigió del núcleo | Propuesto |
| [0030](0030-proveedor-fiscal-por-empresa.md) | Proveedor de documentos electrónicos por empresa | Propuesto |
| [0031](0031-reportes-calendario-e-impresion-como-datos.md) | Calendario, reportes legales, impresión y conservación como datos del paquete | Propuesto |
| [0032](0032-reportes-operativos.md) | Reportes operativos con réplica de lectura y resúmenes diarios | Propuesto |
| [0033](0033-cajas-y-turnos.md) | Cajas, turnos y arqueo de efectivo | Propuesto |
| [0034](0034-cobro-al-emitir.md) | Cobrar la venta de contado al emitirla | Propuesto |
| [0035](0035-trabajo-periodico-por-tenant.md) | Preguntar primero qué tenants tienen trabajo pendiente | Propuesto |
| [0036](0036-lecturas-y-sentencias-preparadas.md) | Lecturas sin transacción y sentencias preparadas | Propuesto |
| [0037](0037-comisiones-de-venta.md) | Comisiones de venta como un libro de movimientos | Propuesto |
| [0038](0038-opciones-por-pais-del-tenant.md) | Ofrecer a cada tenant solo las opciones de sus países | Propuesto |
| [0039](0039-unidades-ligadas-a-una-tasa-y-descuento-de-la-base.md) | Unidades de valor ligadas a una tasa y descuento de la base en las retenciones | Propuesto |
| [0040](0040-comprobantes-de-retencion.md) | Comprobantes de retención emitidos y recibidos | Propuesto |
| [0041](0041-libros-archivos-y-calendario-fiscal.md) | Libros, archivos para el organismo y calendario con dígito de verificación | Propuesto |
| [0042](0042-numero-de-control-del-proveedor-autorizado.md) | Número de control que asigna un proveedor autorizado | Propuesto |
