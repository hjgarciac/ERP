using Erp.Modules.Parties.Contracts;
using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Parties.Domain;

/// <summary>Condiciones de un rol. Las que no correspondan al rol deben venir vacías.</summary>
/// <param name="PaymentTermDays">Días de plazo; 0 = contado.</param>
/// <param name="CreditLimit"><c>null</c> = sin límite definido; 0 = sin crédito.</param>
/// <param name="CreditCurrency">ISO 4217; va siempre con el límite.</param>
/// <param name="SalespersonId">Tercero con el rol de vendedor.</param>
internal sealed record PartyRoleData(
    bool IsActive, int? PaymentTermDays, Guid? PriceListId, decimal? CreditLimit, string? CreditCurrency, Guid? SalespersonId);

/// <summary>Papel de un tercero, con sus condiciones. Se desactiva, no se borra.</summary>
public sealed class PartyRole : TenantOwnedEntity<Guid>
{
    public const int RoleMaxLength = 30;
    public const int PaymentTermMaxDays = 3650;

    /// <summary>Lo que cabe en numeric(19,4).</summary>
    private const decimal CreditLimitBound = 1_000_000_000_000_000m;

    private PartyRole(Guid id)
        : base(id)
    {
    }

    public Guid PartyId { get; private set; }

    /// <summary>Uno de <see cref="PartyRoles"/>.</summary>
    public string Role { get; private set; } = string.Empty;

    public bool IsActive { get; private set; }

    public int? PaymentTermDays { get; private set; }

    public Guid? PriceListId { get; private set; }

    public decimal? CreditLimit { get; private set; }

    public string? CreditCurrency { get; private set; }

    public Guid? SalespersonId { get; private set; }

    internal static Result<PartyRole> Create(Guid partyId, string role, PartyRoleData data)
    {
        if (!PartyRoles.All.Contains(role))
        {
            return Result.Failure<PartyRole>(PartyErrors.RoleUnknown);
        }

        var created = new PartyRole(Guid.CreateVersion7()) { PartyId = partyId, Role = role };
        var changed = created.Change(data);
        return changed.IsSuccess ? Result.Success(created) : Result.Failure<PartyRole>(changed.Error);
    }

    internal Result Change(PartyRoleData data)
    {
        var isCustomer = Role == PartyRoles.Customer;
        var hasPaymentTerm = isCustomer || Role == PartyRoles.Supplier;
        var hasCustomerData = data is not { PriceListId: null, SalespersonId: null, CreditLimit: null, CreditCurrency: null };
        if ((hasCustomerData && !isCustomer) || (data.PaymentTermDays is not null && !hasPaymentTerm))
        {
            return Result.Failure(PartyErrors.RoleDataNotAllowed);
        }

        if (data.PaymentTermDays is < 0 or > PaymentTermMaxDays)
        {
            return Result.Failure(PartyErrors.PaymentTermInvalid);
        }

        if ((data.CreditLimit is null) != (data.CreditCurrency is null) || !IsValidCreditLimit(data.CreditLimit ?? 0))
        {
            return Result.Failure(PartyErrors.CreditLimitInvalid);
        }

        (IsActive, PaymentTermDays, PriceListId, CreditLimit, CreditCurrency, SalespersonId) =
            (data.IsActive, data.PaymentTermDays, data.PriceListId, data.CreditLimit, data.CreditCurrency, data.SalespersonId);
        return Result.Success();
    }

    private static bool IsValidCreditLimit(decimal limit) =>
        limit is >= 0 and < CreditLimitBound && decimal.Round(limit, 4) == limit;
}
