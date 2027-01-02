# Módulo Parties

Maestro único de terceros: clientes, proveedores, empleados, transportistas y vendedores. Las decisiones y su porqué están en
[ADR-0017](../../../docs/adr/0017-terceros.md); aquí, cómo se usa.

## Desde otro módulo

Se referencia `Erp.Modules.Parties.Contracts` y se pide `IPartiesApi`:

```csharp
var customer = await parties.FindAsync(partyId, cancellationToken);                       // null si no existe
var attributes = await parties.GetTaxAttributesAsync(partyId, issuedOn, cancellationToken); // los vigentes ese día
var credit = await parties.GetCreditAsync(partyId, cancellationToken);                    // null = sin límite definido
```

- `issuedOn` es la fecha del documento en la zona horaria de la sucursal. El documento guarda el `Id` de cada valor que usó.
- `credit.Available` es negativo si ya debe más que su límite.
- `IPartiesApi` no comprueba permisos: lo hace quien la llama.

## Lo que aporta cada módulo

| Interfaz | Quién | Mientras no exista |
|---|---|---|
| `IPartyCreditUsage` | Cartera: saldo pendiente de un cliente en una moneda | 0 |
| `IPriceListDirectory` | Listas de precios que se pueden asignar | Ninguna |

Se registran con `services.AddScoped<IPartyCreditUsage, ...>()`; sustituyen a las de este módulo.

## Desde un paquete de país

```csharp
services.AddSingleton<IPartyIdValidator, ...>();       // tipos de identificación y sus reglas
services.AddSingleton<IMunicipalityDirectory, ...>();  // códigos de municipio
services.AddPartyTaxAttributes(
    new PartyTaxAttributeDefinition("grupo.con_opciones", "una", "otra"),
    new PartyTaxAttributeDefinition("grupo.varios_a_la_vez", "una", "otra") { Multiple = true },
    new PartyTaxAttributeDefinition("grupo.texto_libre"));
services.AddTranslations(typeof(...).Assembly);        // parties.id_types.*, parties.tax_attributes.*
```

Un tipo de identificación puede decir cómo se escribe su número con el texto `parties.id_types.{código}_help`: sale debajo del
campo en terceros y en la empresa. Es opcional.

Los códigos y las claves son estables, porque los guardan los terceros, y únicos en la instalación. Si falta una traducción o un
código se repite, la Api no atiende terceros y el error dice cuál.

## Permisos

| Permiso | Permite |
|---|---|
| `parties.parties.read` | Consultar |
| `parties.parties.manage` | Crear y editar terceros, roles, contactos y direcciones |
| `parties.credit.manage` | Cambiar el límite de crédito (además del anterior) |
| `parties.tax_attributes.manage` | Registrar, cerrar y anular atributos fiscales |
