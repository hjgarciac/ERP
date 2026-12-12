using Erp.BuildingBlocks.Parameters;
using Erp.SharedKernel.Domain;

namespace Erp.Modules.Platform.Domain.Parameters;

/// <summary>
/// Valor de un parámetro en un nivel durante un periodo. No se edita: al cambiarlo se cierra y se crea otro, así que las
/// filas cerradas son el historial.
/// </summary>
public sealed class ParameterValue : TenantOwnedEntity<Guid>
{
    private ParameterValue(Guid id, string key, Guid? companyId, Guid? branchId, string value, DateTimeOffset validFrom, DateTimeOffset? validTo)
        : base(id)
    {
        Key = key;
        CompanyId = companyId;
        BranchId = branchId;
        Value = value;
        ValidFrom = validFrom;
        ValidTo = validTo;
    }

    public string Key { get; private set; }

    /// <summary>Con las dos en <c>null</c> rige en todo el tenant.</summary>
    public Guid? CompanyId { get; private set; }

    /// <summary>En una sucursal solo se guarda la sucursal: su empresa la da la jerarquía.</summary>
    public Guid? BranchId { get; private set; }

    public string Value { get; private set; }

    public DateTimeOffset ValidFrom { get; private set; }

    /// <summary><c>null</c> = vigente.</summary>
    public DateTimeOffset? ValidTo { get; private set; }

    public ParameterLevel Level => LevelOf(CompanyId, BranchId);

    public static ParameterLevel LevelOf(Guid? companyId, Guid? branchId) =>
        branchId is not null ? ParameterLevel.Branch : companyId is not null ? ParameterLevel.Company : ParameterLevel.Tenant;

    public static ParameterValue Set(string key, Guid? companyId, Guid? branchId, string value, DateTimeOffset now) =>
        new(Guid.CreateVersion7(now), key, branchId is null ? companyId : null, branchId, value, now, null);

    public void Close(DateTimeOffset now) => ValidTo = now < ValidFrom ? ValidFrom : now;
}
