using Erp.Localization.Abstractions.Parties;
using Erp.Modules.Parties.Contracts;
using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Parties.Domain;

/// <summary>Datos generales editables de un tercero, con la identificación ya validada.</summary>
internal sealed record PartyData(
    PartyKind Kind,
    PartyIdentification Identification,
    string? FirstName,
    string? MiddleName,
    string? LastName,
    string? SecondLastName,
    string? LegalName,
    string? TradeName,
    bool IsActive);

/// <summary>
/// Persona o empresa con la que se trata, una sola vez aunque sea a la vez cliente y proveedor. Se desactiva, no se borra.
/// </summary>
public sealed class Party : TenantOwnedEntity<Guid>
{
    public const int IdTypeMaxLength = 30;
    public const int IdNumberMaxLength = 50;
    public const int CheckDigitMaxLength = 5;
    public const int PersonNameMaxLength = 60;
    public const int LegalNameMaxLength = 200;

    /// <summary>Cabe la razón social y también los cuatro nombres de una persona con sus espacios.</summary>
    public const int DisplayNameMaxLength = 250;

    private Party(Guid id)
        : base(id)
    {
    }

    /// <summary><c>null</c> = común a todas las empresas. No cambia.</summary>
    public Guid? CompanyId { get; private set; }

    public PartyKind Kind { get; private set; }

    public string IdType { get; private set; } = string.Empty;

    /// <summary>En la forma canónica que da el validador.</summary>
    public string IdNumber { get; private set; } = string.Empty;

    public string? IdCheckDigit { get; private set; }

    public string? FirstName { get; private set; }

    public string? MiddleName { get; private set; }

    public string? LastName { get; private set; }

    public string? SecondLastName { get; private set; }

    /// <summary>Solo personas jurídicas.</summary>
    public string? LegalName { get; private set; }

    public string? TradeName { get; private set; }

    /// <summary>Razón social, o nombres y apellidos.</summary>
    public string DisplayName { get; private set; } = string.Empty;

    /// <summary>Sobre lo que se busca, sin tildes ni mayúsculas. Lo calcula la base.</summary>
    public string SearchText { get; private set; } = string.Empty;

    public bool IsActive { get; private set; }

    public PartyIdentification Identification => new(IdType, IdNumber, IdCheckDigit);

    internal static Result<Party> Create(Guid? companyId, PartyData data)
    {
        var party = new Party(Guid.CreateVersion7()) { CompanyId = companyId };
        var changed = party.Change(data);
        return changed.IsSuccess ? Result.Success(party) : Result.Failure<Party>(changed.Error);
    }

    internal Result Change(PartyData data)
    {
        var isPerson = data.Kind == PartyKind.Person;
        // Al cambiar de tipo de persona no quedan los nombres del otro.
        string?[] names = isPerson
            ? [.. new[] { data.FirstName, data.MiddleName, data.LastName, data.SecondLastName }.Select(PartyText.EmptyToNull)]
            : [null, null, null, null];
        var legalName = isPerson ? null : PartyText.EmptyToNull(data.LegalName);
        var tradeName = PartyText.EmptyToNull(data.TradeName);
        if (isPerson ? names[0] is null || names[2] is null : legalName is null)
        {
            return Result.Failure(PartyErrors.NameRequired);
        }

        if (!names.All(n => PartyText.Fits(n, PersonNameMaxLength)) || !PartyText.Fits(legalName, LegalNameMaxLength) ||
            !PartyText.Fits(tradeName, LegalNameMaxLength))
        {
            return Result.Failure(PartyErrors.TextTooLong);
        }

        (Kind, IsActive) = (data.Kind, data.IsActive);
        (IdType, IdNumber, IdCheckDigit) = (data.Identification.Type, data.Identification.Number, data.Identification.CheckDigit);
        (FirstName, MiddleName, LastName, SecondLastName) = (names[0], names[1], names[2], names[3]);
        (LegalName, TradeName) = (legalName, tradeName);
        DisplayName = legalName ?? string.Join(' ', names.OfType<string>());
        return Result.Success();
    }
}
