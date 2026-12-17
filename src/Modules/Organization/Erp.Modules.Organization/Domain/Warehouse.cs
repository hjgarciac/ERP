using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Organization.Domain;

public enum WarehouseType
{
    /// <summary>Un lugar físico con existencias disponibles.</summary>
    Normal = 1,

    /// <summary>Mercancía que va de un almacén a otro.</summary>
    Transit = 2,

    /// <summary>Sin lugar físico, p. ej. consignación o ajustes.</summary>
    Virtual = 3,
}

/// <summary>Almacén de una sucursal, de la que no puede salir.</summary>
public sealed class Warehouse : TenantOwnedEntity<Guid>
{
    private Warehouse(Guid id, Guid branchId)
        : base(id)
    {
        BranchId = branchId;
    }

    public Guid BranchId { get; private set; }

    /// <summary>Único en la sucursal.</summary>
    public string Code { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    public WarehouseType Type { get; private set; }

    /// <summary>Si se puede despachar más de lo que hay.</summary>
    public bool AllowsNegativeStock { get; private set; }

    public bool IsActive { get; private set; }

    public static Result<Warehouse> Create(
        Guid branchId, string? code, string? name, WarehouseType type, bool allowsNegativeStock, bool isActive)
    {
        var warehouse = new Warehouse(Guid.CreateVersion7(), branchId);
        var changed = warehouse.Change(code, name, type, allowsNegativeStock, isActive);
        return changed.IsSuccess ? Result.Success(warehouse) : Result.Failure<Warehouse>(changed.Error);
    }

    public Result Change(string? code, string? name, WarehouseType type, bool allowsNegativeStock, bool isActive)
    {
        if (StructureRules.Check(code, name) is { } error)
        {
            return Result.Failure(error);
        }

        (Code, Name) = (StructureRules.NormalizeCode(code)!, StructureRules.NormalizeName(name)!);
        (Type, AllowsNegativeStock, IsActive) = (type, allowsNegativeStock, isActive);
        return Result.Success();
    }
}
