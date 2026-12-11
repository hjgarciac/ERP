namespace Erp.Modules.Catalog.Contracts.Products;

/// <summary>Vista pública de un producto para otros módulos.</summary>
public sealed record ProductDto(Guid Id, string Sku, string Name);
