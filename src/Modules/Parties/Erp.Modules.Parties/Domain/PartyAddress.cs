using System.Text.RegularExpressions;
using Erp.Modules.Parties.Contracts;
using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Parties.Domain;

/// <summary>Cómo queda una dirección.</summary>
/// <param name="Name">Para reconocerla: «Principal», «Bodega norte».</param>
/// <param name="MunicipalityCode">Código según el catálogo del país.</param>
internal sealed record PartyAddressData(
    string? Name, string? Line, string? CountryCode, string? MunicipalityCode, string? PostalCode, bool IsPrimary, bool IsActive);

/// <summary>Dirección de un tercero.</summary>
public sealed partial class PartyAddress : TenantOwnedEntity<Guid>
{
    public const int NameMaxLength = 60;
    public const int LineMaxLength = 300;
    public const int MunicipalityMaxLength = 20;
    public const int PostalCodeMaxLength = 20;

    private PartyAddress(Guid id)
        : base(id)
    {
    }

    public Guid PartyId { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public string Line { get; private set; } = string.Empty;

    /// <summary>ISO 3166-1, dos letras.</summary>
    public string CountryCode { get; private set; } = string.Empty;

    public string? MunicipalityCode { get; private set; }

    public string? PostalCode { get; private set; }

    /// <summary>Como mucho una por tercero, y activa.</summary>
    public bool IsPrimary { get; private set; }

    public bool IsActive { get; private set; }

    internal static Result<PartyAddress> Create(Guid partyId, PartyAddressData data, IEnumerable<IMunicipalityDirectory> municipalities)
    {
        var address = new PartyAddress(Guid.CreateVersion7()) { PartyId = partyId };
        var changed = address.Change(data, municipalities);
        return changed.IsSuccess ? Result.Success(address) : Result.Failure<PartyAddress>(changed.Error);
    }

    internal Result Change(PartyAddressData data, IEnumerable<IMunicipalityDirectory> municipalities)
    {
        if (PartyText.EmptyToNull(data.Name) is not { } name || PartyText.EmptyToNull(data.Line) is not { } line ||
            data.CountryCode is null || !CountryPattern().IsMatch(data.CountryCode))
        {
            return Result.Failure(PartyErrors.AddressIncomplete);
        }

        var (municipality, postalCode) = (PartyText.EmptyToNull(data.MunicipalityCode), PartyText.EmptyToNull(data.PostalCode));
        if (!PartyText.Fits(name, NameMaxLength) || !PartyText.Fits(line, LineMaxLength) ||
            !PartyText.Fits(municipality, MunicipalityMaxLength) || !PartyText.Fits(postalCode, PostalCodeMaxLength))
        {
            return Result.Failure(PartyErrors.TextTooLong);
        }

        if (municipality is not null && municipalities.FirstOrDefault(m => m.Country == data.CountryCode) is { } directory &&
            directory.FindName(municipality) is null)
        {
            return Result.Failure(PartyErrors.MunicipalityInvalid);
        }

        (Name, Line, CountryCode, MunicipalityCode, PostalCode) = (name, line, data.CountryCode, municipality, postalCode);
        (IsPrimary, IsActive) = (data.IsPrimary && data.IsActive, data.IsActive);
        return Result.Success();
    }

    /// <summary>Otra pasa a ser la principal.</summary>
    internal void Demote() => IsPrimary = false;

    [GeneratedRegex(@"^[A-Z]{2}\z", RegexOptions.CultureInvariant)]
    private static partial Regex CountryPattern();
}
