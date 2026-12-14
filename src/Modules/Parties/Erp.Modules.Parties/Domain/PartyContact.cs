using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Parties.Domain;

internal sealed record PartyContactData(string? Name, string? Position, string? Email, string? Phone, bool IsPrimary, bool IsActive);

/// <summary>Persona con la que se habla en un tercero.</summary>
public sealed class PartyContact : TenantOwnedEntity<Guid>
{
    public const int NameMaxLength = 150;
    public const int PositionMaxLength = 100;
    public const int EmailMaxLength = 254;
    public const int PhoneMaxLength = 40;

    private PartyContact(Guid id)
        : base(id)
    {
    }

    public Guid PartyId { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public string? Position { get; private set; }

    public string? Email { get; private set; }

    public string? Phone { get; private set; }

    /// <summary>Como mucho uno por tercero, y activo.</summary>
    public bool IsPrimary { get; private set; }

    public bool IsActive { get; private set; }

    internal static Result<PartyContact> Create(Guid partyId, PartyContactData data)
    {
        var contact = new PartyContact(Guid.CreateVersion7()) { PartyId = partyId };
        var changed = contact.Change(data);
        return changed.IsSuccess ? Result.Success(contact) : Result.Failure<PartyContact>(changed.Error);
    }

    internal Result Change(PartyContactData data)
    {
        if (PartyText.EmptyToNull(data.Name) is not { } name)
        {
            return Result.Failure(PartyErrors.ContactNameRequired);
        }

        var (position, email, phone) =
            (PartyText.EmptyToNull(data.Position), PartyText.EmptyToNull(data.Email), PartyText.EmptyToNull(data.Phone));
        if (!PartyText.Fits(name, NameMaxLength) || !PartyText.Fits(position, PositionMaxLength) ||
            !PartyText.Fits(email, EmailMaxLength) || !PartyText.Fits(phone, PhoneMaxLength))
        {
            return Result.Failure(PartyErrors.TextTooLong);
        }

        (Name, Position, Email, Phone) = (name, position, email, phone);
        (IsPrimary, IsActive) = (data.IsPrimary && data.IsActive, data.IsActive);
        return Result.Success();
    }

    /// <summary>Otro pasa a ser el principal.</summary>
    internal void Demote() => IsPrimary = false;
}
