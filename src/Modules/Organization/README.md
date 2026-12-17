# Módulo Organization

Empresas, sucursales, almacenes, ubicaciones y numeración de documentos. Las decisiones y su porqué están en
[ADR-0016](../../../docs/adr/0016-organizacion-y-numeracion.md); aquí, cómo se usa.

## Numerar un documento desde otro módulo

Se referencia `Erp.Modules.Organization.Contracts`, se declara el tipo de documento y se pide `INumberingService`:

```csharp
services.AddDocumentTypes("sales", new DocumentTypeDefinition("sales.invoice"));
```

```csharp
// Antes de la transacción: elige la serie, no consume nada.
var selection = await numbering.SelectAsync(new NumberingRequest("sales.invoice", branchId, pointOfSale), cancellationToken);
if (selection.IsFailure) { return selection.Error; }

await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
// ... el resto del trabajo primero: la serie queda bloqueada desde NextAsync hasta el final.
var number = await numbering.NextAsync(selection.Value.SeriesId, transaction.GetDbTransaction(), cancellationToken);
if (number.IsFailure) { return number.Error; }                    // organization.numbering.expired, .exhausted...

invoice.Issue(number.Value, selection.Value.RuleSetId);
await db.SaveChangesAsync(cancellationToken);
await transaction.CommitAsync(cancellationToken);
```

- Solo al **emitir**, nunca al crear el borrador. Si la transacción se revierte, el número lo recibe el siguiente documento.
- `IssuedOn` es la fecha de emisión en la zona horaria de la sucursal.
- El documento guarda la serie, el número y `RuleSetId` (la versión de las reglas que la eligió).
- El tipo se traduce en `documentTypes` de `web/src/shared/i18n/locales/*/organization.json`.

## Elegir entre varias series

Con una sola serie vigente por tipo y sucursal no hace falta nada. Con varias, se publica en `/admin/rules` un conjunto con código
`numbering` de tipo `organization.numbering`. Condiciones: `document.type`, `branch.code`, `company.tax_id` y `point_of_sale`;
resultado: `series`, el código de la serie en esa sucursal. Decide la regla de mayor prioridad que se cumpla.

## Alcance de los datos

`IAccessControl` ya conoce la jerarquía: un permiso en una empresa vale en sus sucursales y almacenes. Cada módulo lo usa como
explica [ADR-0011](../../../docs/adr/0011-autorizacion-roles-alcance.md).

## Avisos

`Erp.Worker` revisa las series cada `Organization:NumberingAlerts:IntervalMinutes` y publica `NumberingSeriesAlerted` una vez al día
por serie mientras esté por agotarse, agotada, por vencer o vencida. Desactivarla deja de avisar.

## Permisos

| Permiso | Para |
|---------|------|
| `organization.structure.read` | Ver empresas, sucursales, almacenes y ubicaciones |
| `organization.companies.manage` | Crear y cambiar empresas (solo en todo el tenant) |
| `organization.branches.manage` | Crear y cambiar sucursales |
| `organization.warehouses.manage` | Crear y cambiar almacenes |
| `organization.locations.manage` | Organizar las ubicaciones |
| `organization.numbering.read` | Ver las series y sus avisos |
| `organization.numbering.manage` | Crear y cambiar series |

Las empresas y sucursales activas las limita el plan; tener más de un almacén necesita la funcionalidad `multi_warehouse`.
