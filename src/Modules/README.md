# src/Modules

Un directorio por módulo de negocio (plataforma, terceros, catálogo, inventario, ventas, compras,
cartera, monedas, impuestos, reportes, integraciones).

Cada módulo tiene dos proyectos:
- `Erp.Modules.<Modulo>` – implementación (carpetas Domain, Application, Infrastructure, Endpoints).
- `Erp.Modules.<Modulo>.Contracts` – lo ÚNICO que otros módulos pueden referenciar.

Cada módulo tiene su propio esquema de BD y su propio DbContext. Ver ADR-0001.

Reglas configurables (impuestos, aprobaciones, límites) desde cualquier módulo: [Rules](Rules/README.md).

Convertir importes entre monedas y registrar tasas: [Currencies](Currencies/README.md).

Numerar documentos y conocer la empresa, sucursal o almacén: [Organization](Organization/README.md).

Clientes, proveedores y demás terceros, con sus atributos fiscales a una fecha: [Parties](Parties/README.md).

Productos, conversión de unidades y precio de una venta: [Catalog](Catalog/README.md).

Mover y reservar existencias: [Inventory](Inventory/README.md).

Reportes, tablero y resúmenes diarios: [Reports](Reports/README.md).
