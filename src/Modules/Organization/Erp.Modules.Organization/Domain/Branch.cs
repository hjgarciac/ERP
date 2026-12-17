using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Organization.Domain;

/// <summary>Sucursal de una empresa, de la que no puede salir. Su zona horaria decide la fecha de sus documentos.</summary>
public sealed class Branch : TenantOwnedEntity<Guid>
{
    public const int AddressMaxLength = 300;

    private Branch(Guid id, Guid companyId)
        : base(id)
    {
        CompanyId = companyId;
    }

    public Guid CompanyId { get; private set; }

    /// <summary>Único en la empresa.</summary>
    public string Code { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    public string? Address { get; private set; }

    /// <summary>Nombre IANA.</summary>
    public string TimeZone { get; private set; } = string.Empty;

    public bool IsActive { get; private set; }

    public static Result<Branch> Create(Guid companyId, string? code, string? name, string? address, string? timeZone, bool isActive)
    {
        var branch = new Branch(Guid.CreateVersion7(), companyId);
        var changed = branch.Change(code, name, address, timeZone, isActive);
        return changed.IsSuccess ? Result.Success(branch) : Result.Failure<Branch>(changed.Error);
    }

    public Result Change(string? code, string? name, string? address, string? timeZone, bool isActive)
    {
        if (StructureRules.Check(code, name) is { } error)
        {
            return Result.Failure(error);
        }

        var trimmed = StructureRules.EmptyToNull(address);
        if (trimmed is { Length: > AddressMaxLength })
        {
            return Result.Failure(OrganizationErrors.AddressTooLong);
        }

        if (!StructureRules.LooksLikeTimeZone(timeZone))
        {
            return Result.Failure(OrganizationErrors.TimeZoneInvalid);
        }

        (Code, Name) = (StructureRules.NormalizeCode(code)!, StructureRules.NormalizeName(name)!);
        (Address, TimeZone, IsActive) = (trimmed, timeZone!, isActive);
        return Result.Success();
    }
}
