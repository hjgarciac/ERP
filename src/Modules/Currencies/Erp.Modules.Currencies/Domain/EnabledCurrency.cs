using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;
using Erp.SharedKernel.ValueObjects;

namespace Erp.Modules.Currencies.Domain;

/// <summary>Cómo redondea una moneda en el punto medio.</summary>
public enum RoundingPolicy
{
    /// <summary>Comercial: 0,5 se aleja de cero.</summary>
    HalfUp = 1,

    /// <summary>Bancario: 0,5 va al par más cercano.</summary>
    HalfEven = 2,

    /// <summary>Trunca los decimales sobrantes.</summary>
    Down = 3,
}

/// <summary>Moneda que usa el tenant, con sus decimales y su redondeo. Se deshabilita, no se borra.</summary>
public sealed class EnabledCurrency : TenantOwnedEntity<Guid>
{
    private EnabledCurrency(Guid id, Guid? companyId, string code, int decimalPlaces, RoundingPolicy rounding, bool isActive)
        : base(id)
    {
        CompanyId = companyId;
        Code = code;
        DecimalPlaces = decimalPlaces;
        Rounding = rounding;
        IsActive = isActive;
    }

    /// <summary>Empresa a la que se limita; <c>null</c> = todo el tenant. Siempre <c>null</c> hasta que existan empresas (P13).</summary>
    public Guid? CompanyId { get; private set; }

    public string Code { get; private set; }

    /// <summary>Puede ser menor que el de ISO 4217: hay monedas con centavos que ya nadie usa.</summary>
    public int DecimalPlaces { get; private set; }

    public RoundingPolicy Rounding { get; private set; }

    public bool IsActive { get; private set; }

    public static Result<EnabledCurrency> Create(string code, int? decimalPlaces, RoundingPolicy rounding, bool isActive)
    {
        if (IsoCurrencies.Find(code) is not { } standard)
        {
            return Result.Failure<EnabledCurrency>(CurrencyErrors.NotFound.With("currency", code));
        }

        var currency = new EnabledCurrency(Guid.CreateVersion7(), null, code, standard, rounding, isActive);
        var changed = currency.Change(decimalPlaces ?? standard, rounding, isActive);
        return changed.IsSuccess ? Result.Success(currency) : Result.Failure<EnabledCurrency>(changed.Error);
    }

    public Result Change(int decimalPlaces, RoundingPolicy rounding, bool isActive)
    {
        var maximum = IsoCurrencies.Find(Code) ?? DecimalPlaces;
        if (decimalPlaces < 0 || decimalPlaces > maximum)
        {
            return Result.Failure(CurrencyErrors.DecimalPlacesInvalid.With("max", maximum));
        }

        (DecimalPlaces, Rounding, IsActive) = (decimalPlaces, rounding, isActive);
        return Result.Success();
    }

    public Currency ToCurrency() => new(Code, DecimalPlaces, Rounding switch
    {
        RoundingPolicy.HalfEven => MidpointRounding.ToEven,
        RoundingPolicy.Down => MidpointRounding.ToZero,
        _ => MidpointRounding.AwayFromZero,
    });
}
