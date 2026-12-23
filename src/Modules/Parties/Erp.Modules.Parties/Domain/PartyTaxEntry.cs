using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Parties.Domain;

/// <summary>
/// Valor de un atributo fiscal durante unas fechas. El valor y su inicio no cambian nunca (un documento pudo usarlo): solo se
/// cierra o, si fue un error, se anula y queda en el historial.
/// </summary>
public sealed class PartyTaxEntry : TenantOwnedEntity<Guid>
{
    public const int ValueMaxLength = 200;

    private PartyTaxEntry(Guid id)
        : base(id)
    {
    }

    public Guid PartyId { get; private set; }

    public string Key { get; private set; } = string.Empty;

    public string Value { get; private set; } = string.Empty;

    public DateOnly ValidFrom { get; private set; }

    /// <summary>Último día en que rige; <c>null</c> = sin fin.</summary>
    public DateOnly? ValidTo { get; private set; }

    /// <summary>Se registró por error: no rige en ninguna fecha.</summary>
    public bool IsVoided { get; private set; }

    public bool AppliesOn(DateOnly date) => !IsVoided && ValidFrom <= date && (ValidTo is null || date <= ValidTo);

    /// <summary>
    /// Registra un valor nuevo. Si el anterior no tenía fin, termina el día antes; con cualquier otro que comparta fechas, falla.
    /// </summary>
    /// <param name="history">Los valores del tercero que no pueden regir a la vez que este.</param>
    /// <param name="partyId">Tercero.</param>
    /// <param name="key">Clave, que el paquete de localización define.</param>
    /// <param name="value">Valor ya comprobado.</param>
    /// <param name="validFrom">Primer día.</param>
    /// <param name="validTo">Último día.</param>
    internal static Result<PartyTaxEntry> Register(
        IReadOnlyCollection<PartyTaxEntry> history, Guid partyId, string key, string value, DateOnly validFrom, DateOnly? validTo)
    {
        if (validTo < validFrom)
        {
            return Result.Failure<PartyTaxEntry>(PartyErrors.ValidityInvalid);
        }

        var open = history.FirstOrDefault(a => !a.IsVoided && a.ValidTo is null && a.ValidFrom < validFrom);
        if (history.Any(a => a != open && a.Overlaps(validFrom, validTo)))
        {
            return Result.Failure<PartyTaxEntry>(PartyErrors.ValidityOverlap);
        }

        open?.ValidTo = validFrom.AddDays(-1);
        return Result.Success(new PartyTaxEntry(Guid.CreateVersion7())
        {
            PartyId = partyId, Key = key, Value = value, ValidFrom = validFrom, ValidTo = validTo,
        });
    }

    /// <summary>Cambia hasta cuándo rige.</summary>
    /// <param name="history">Los valores del tercero que no pueden regir a la vez que este.</param>
    /// <param name="validTo"><c>null</c> = vuelve a no tener fin.</param>
    internal Result End(IReadOnlyCollection<PartyTaxEntry> history, DateOnly? validTo)
    {
        if (IsVoided)
        {
            return Result.Failure(PartyErrors.TaxAttributeNotFound);
        }

        if (validTo < ValidFrom)
        {
            return Result.Failure(PartyErrors.ValidityInvalid);
        }

        if (history.Any(a => a.Id != Id && a.Overlaps(ValidFrom, validTo)))
        {
            return Result.Failure(PartyErrors.ValidityOverlap);
        }

        ValidTo = validTo;
        return Result.Success();
    }

    internal void Void() => IsVoided = true;

    private bool Overlaps(DateOnly from, DateOnly? to) =>
        !IsVoided && (to is null || ValidFrom <= to) && (ValidTo is null || from <= ValidTo);
}
