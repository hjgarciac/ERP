using Erp.BuildingBlocks.Authorization;
using Erp.SharedKernel.Domain;

namespace Erp.Modules.Identity.Domain.Roles;

/// <summary>
/// Rol asignado a un usuario en todo el tenant o en una sola empresa, sucursal o almacén. Para varios alcances hay varias
/// asignaciones. Sin clave foránea hacia esas tablas, que son de otro módulo: su existencia se comprueba al asignar.
/// </summary>
public sealed class UserRole : TenantOwnedEntity<Guid>
{
    private UserRole(Guid id, Guid userId, Guid roleId)
        : base(id)
    {
        UserId = userId;
        RoleId = roleId;
    }

    public Guid UserId { get; private set; }

    public Guid RoleId { get; private set; }

    public Guid? CompanyId { get; private set; }

    public Guid? BranchId { get; private set; }

    public Guid? WarehouseId { get; private set; }

    /// <summary><c>null</c> = todo el tenant.</summary>
    public DataScopeRef? Scope =>
        WarehouseId is { } warehouse ? new DataScopeRef(DataScopeKind.Warehouse, warehouse)
        : BranchId is { } branch ? new DataScopeRef(DataScopeKind.Branch, branch)
        : CompanyId is { } company ? new DataScopeRef(DataScopeKind.Company, company)
        : null;

    public static UserRole Assign(Guid userId, Guid roleId, DataScopeRef? scope) =>
        new(Guid.CreateVersion7(), userId, roleId)
        {
            CompanyId = scope is { Kind: DataScopeKind.Company } company ? company.Id : null,
            BranchId = scope is { Kind: DataScopeKind.Branch } branch ? branch.Id : null,
            WarehouseId = scope is { Kind: DataScopeKind.Warehouse } warehouse ? warehouse.Id : null,
        };
}
