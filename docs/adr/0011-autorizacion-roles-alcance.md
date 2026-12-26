---
status: propuesto
date: 2026-12-12
---
# ADR-0011: Roles, alcance y segregación de funciones

## Contexto
Cada tenant define sus roles y los asigna en todo el tenant o en una empresa, sucursal o almacén. Una misma persona puede
ser vendedora en una sucursal y supervisora en otra. Quitar un permiso debe notarse sin reiniciar ni volver a entrar.

## Decisión
- **Permiso efectivo = plan ∩ rol ∩ alcance.** Cada módulo declara sus permisos en código; al arrancar (Api y Worker) y al
  migrar se copian a `identity.permission`. Uno que ya nadie declara se marca como retirado, no se borra.
- **Cada asignación vale por separado.** Permisos, alcance y límites no se mezclan: un descuento del 30 % en la sucursal B no
  sirve en la A. Una asignación tiene un solo alcance; para dos sucursales hay dos asignaciones.
- **Roles predefinidos no editables**, calculados de lo que declaran los módulos (`DefaultRoles`): un módulo nuevo los
  amplía sin migrar datos. Para personalizar uno se duplica.
- **Vendedor y Cajero son roles distintos.** El vendedor vende y no registra cobros; el cajero emite tiquetes de mostrador y
  registra recibos, pero no factura, no anula, no hace notas ni desaplica pagos. Quien hace las dos cosas tiene los dos roles.
- **Administrador** es el indicador `app_user.is_administrator`: siempre de todo el tenant, solo lo da o quita otro
  administrador y siempre queda al menos uno activo.
- **Sin escalada.** Quien administra roles sin ser administrador no puede conceder más permisos, alcance ni límite de los que
  tiene, ni cambiar su propio acceso.
- **Límites de valor** (`role_limit`): clave, máximo y moneda. Sin límite no hay restricción; un importe en otra moneda no
  cabe, porque autorizar no convierte divisas.
- **Segregación de funciones**: un módulo declara sus documentos aprobables (`AddApprovableResources`) y llama a
  `ISegregationOfDuties` al aprobar. Rige por defecto, también para administradores; cada tenant la desactiva por tipo.
- **Caché en Redis** por tenant con una «generación»: invalidar es cambiarla. La Api lo hace tras guardar y el evento
  `RolesChanged` (outbox) lo garantiza desde el Worker. Sin Redis se lee de la base.

## Uso en un módulo
- `.RequirePermission("modulo.recurso.accion")`: exige el permiso en todo el tenant.
- `.RequirePermission(permiso, DataScopeKind.Warehouse, "warehouseId")`: alcance tomado de la ruta.
- `.RequirePermissionInAnyScope(permiso)`: basta tenerlo en algún alcance. El endpoint **debe** filtrar con
  `IAccessControl.GetAllowedScopesAsync` + `WhereInScope`, o comprobar el registro leído con `AuthorizeAsync`.
- `IAccessControl.AuthorizeValueAsync`: además comprueba un límite.

## Consecuencias
- La jerarquía y la existencia de empresas, sucursales y almacenes las aporta `Organization` (ADR-0016). `user_role` guarda sus
  ids sin clave foránea, porque esas tablas son de otro módulo.
- Si Redis no responde justo al quitar un permiso, la caché anterior puede valer hasta que el Worker procese el evento.
- Exigir 2FA por rol (`SecurityPolicy.MfaRequiredRoleIds`) sigue sin exponerse en la API.
