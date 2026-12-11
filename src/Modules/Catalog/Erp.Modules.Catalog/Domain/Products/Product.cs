using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Catalog.Domain.Products;

/// <summary>Producto del catálogo (agregado de ejemplo; se ampliará en el módulo real).</summary>
public sealed class Product : AggregateRoot<Guid>, ITenantOwned
{
    private Product(Guid id, Guid tenantId, string sku, string name)
        : base(id)
    {
        TenantId = tenantId;
        Sku = sku;
        Name = name;
    }

    public Guid TenantId { get; }

    public string Sku { get; private set; }

    public string Name { get; private set; }

    public static Result<Product> Create(Guid tenantId, string sku, string name)
    {
        sku = sku?.Trim() ?? string.Empty;
        if (sku.Length == 0)
        {
            return Result.Failure<Product>(ProductErrors.SkuRequired);
        }

        if (sku.Length > ProductErrors.SkuMaxLength)
        {
            return Result.Failure<Product>(ProductErrors.SkuTooLong);
        }

        var nameError = ValidateName(ref name);
        if (nameError is not null)
        {
            return Result.Failure<Product>(nameError);
        }

        return Result.Success(new Product(Guid.CreateVersion7(), tenantId, sku, name));
    }

    public Result Rename(string name)
    {
        var nameError = ValidateName(ref name);
        if (nameError is not null)
        {
            return Result.Failure(nameError);
        }

        Name = name;
        return Result.Success();
    }

    private static Error? ValidateName(ref string name)
    {
        name = name?.Trim() ?? string.Empty;
        if (name.Length == 0)
        {
            return ProductErrors.NameRequired;
        }

        return name.Length > ProductErrors.NameMaxLength ? ProductErrors.NameTooLong : null;
    }
}
