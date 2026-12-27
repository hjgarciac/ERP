# Módulo Catalog

Productos, variantes, kits, unidades de medida y listas de precios. Las decisiones y su porqué están en
[ADR-0018](../../../docs/adr/0018-catalogo-y-precios.md); aquí, cómo se usa.

## Desde otro módulo

Se referencia `Erp.Modules.Catalog.Contracts`:

```csharp
var product = await products.FindAsync(productId, cancellationToken);                   // ICatalogProductsApi; null si no existe
var match = await products.FindByBarcodeAsync(code, cancellationToken);                 // producto y unidad; null si nadie lo tiene
var units = await products.ToBaseQuantityAsync(productId, 2, "box", cancellationToken); // 24, o un error si no es exacta
var price = await prices.ResolveAsync(                                                  // IPriceResolver
    new PriceRequest(productId, "box", 2, "COP", issuedOn, customerId), cancellationToken);
```

- Para varias líneas, `ToBaseQuantitiesAsync` y `ResolveManyAsync`: responden en el mismo orden y con las mismas consultas que una sola.
- Las existencias se llevan siempre en la unidad base: se guarda lo que devuelve `ToBaseQuantityAsync`.
- `issuedOn` es la fecha del documento en la zona horaria de la sucursal.
- `price.UnitPrice` es por la unidad pedida y viene sin redondear. El documento guarda `PriceId`.
- Con variantes (`HasVariants`), lo que se mueve y se vende es la variante.
- Ninguna comprueba permisos: lo hace quien las llama.

## Lo que aporta cada módulo

| Interfaz | Quién | Sin ese módulo |
|---|---|---|
| `IProductStock` (`Inventory.Contracts`) | Inventario: si alguno de esos productos tiene existencias; impide moverlos hasta que termine la transacción | Ninguno las tiene |

## Desde un paquete de país

```csharp
services.AddProductTaxCategories(new ProductTaxCategoryDefinition("grupo.clave"));
services.AddTranslations(typeof(...).Assembly);   // catalog.tax_categories.grupo.clave
```

Las claves son estables, porque las guardan los productos y las usan las reglas, y únicas en la instalación.

## Permisos

| Permiso | Permite |
|---|---|
| `catalog.products.read` | Consultar productos, unidades y categorías |
| `catalog.products.write` | Crearlos y editarlos |
| `catalog.prices.read` | Consultar listas y precios |
| `catalog.prices.write` | Crear listas, y registrar, cerrar y anular precios |
