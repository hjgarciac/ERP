using Erp.Modules.Parties.Contracts;

namespace Erp.Modules.Parties.Application;

internal sealed class PartiesApi(IPartyRepository repository, IPartyCreditUsage usage) : IPartiesApi
{
    public async Task<PartySummary?> FindAsync(Guid partyId, CancellationToken cancellationToken) =>
        await repository.FindAsync(partyId, cancellationToken) is not { } party
            ? null
            : new PartySummary(
                party.Id, party.CompanyId, party.Kind, party.Identification, party.DisplayName, party.IsActive,
                [.. (await repository.ListRolesAsync(partyId, cancellationToken)).Where(r => r.IsActive).Select(r => r.Role)]);

    public async Task<IReadOnlyList<PartyTaxAttributeValue>> GetTaxAttributesAsync(
        Guid partyId, DateOnly date, CancellationToken cancellationToken) =>
    [
        .. (await repository.ListTaxAttributesAsync(partyId, cancellationToken))
            .Where(a => a.AppliesOn(date))
            .OrderBy(a => a.Key, StringComparer.Ordinal)
            .Select(a => new PartyTaxAttributeValue(a.Id, a.Key, a.Value, a.ValidFrom, a.ValidTo)),
    ];

    public async Task<PartyCredit?> GetCreditAsync(Guid partyId, CancellationToken cancellationToken) =>
        (await repository.ListRolesAsync(partyId, cancellationToken))
            .FirstOrDefault(r => r is { Role: PartyRoles.Customer, IsActive: true }) is { CreditLimit: { } limit, CreditCurrency: { } currency }
            ? new PartyCredit(limit, currency, await usage.GetUsedAsync(partyId, currency, cancellationToken))
            : null;

    public async Task<Guid?> GetPriceListIdAsync(Guid partyId, CancellationToken cancellationToken) =>
        (await repository.ListRolesAsync(partyId, cancellationToken))
            .FirstOrDefault(r => r is { Role: PartyRoles.Customer, IsActive: true })?.PriceListId;
}
