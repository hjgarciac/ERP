using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Organization.Domain;

/// <summary>Lugar dentro de un almacén (zona, pasillo, estante...), que puede contener otros.</summary>
public sealed class Location : TenantOwnedEntity<Guid>
{
    private Location(Guid id, Guid warehouseId)
        : base(id)
    {
        WarehouseId = warehouseId;
    }

    public Guid WarehouseId { get; private set; }

    /// <summary><c>null</c> = está directamente en el almacén.</summary>
    public Guid? ParentId { get; private set; }

    /// <summary>Único en el almacén, a cualquier profundidad.</summary>
    public string Code { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    public bool IsActive { get; private set; }

    /// <summary>Ubicación nueva.</summary>
    /// <param name="warehouseId">Almacén.</param>
    /// <param name="parentId">Superior, si la tiene.</param>
    /// <param name="parentAndAncestors">La superior y las que la contienen, todas de ese almacén.</param>
    /// <param name="code">Código.</param>
    /// <param name="name">Nombre.</param>
    /// <param name="isActive">Si se puede usar.</param>
    public static Result<Location> Create(
        Guid warehouseId, Guid? parentId, IReadOnlyCollection<Guid> parentAndAncestors, string? code, string? name, bool isActive)
    {
        var location = new Location(Guid.CreateVersion7(), warehouseId);
        var changed = location.Change(parentId, parentAndAncestors, code, name, isActive);
        return changed.IsSuccess ? Result.Success(location) : Result.Failure<Location>(changed.Error);
    }

    public Result Change(Guid? parentId, IReadOnlyCollection<Guid> parentAndAncestors, string? code, string? name, bool isActive)
    {
        ArgumentNullException.ThrowIfNull(parentAndAncestors);
        if (StructureRules.Check(code, name) is { } error)
        {
            return Result.Failure(error);
        }

        if (parentAndAncestors.Contains(Id))
        {
            return Result.Failure(OrganizationErrors.LocationCycle);
        }

        if (parentId is { } parent && !parentAndAncestors.Contains(parent))
        {
            return Result.Failure(OrganizationErrors.ParentLocationInvalid);
        }

        (ParentId, Code, Name, IsActive) =
            (parentId, StructureRules.NormalizeCode(code)!, StructureRules.NormalizeName(name)!, isActive);
        return Result.Success();
    }
}
