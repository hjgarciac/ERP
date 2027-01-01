using Erp.Modules.Parties.Contracts;
using Erp.Modules.Parties.Domain;

namespace Erp.Modules.Parties.Application;

internal sealed class PartiesApi(IPartyRepository repository, IPartyCreditUsage usage) : IPartiesApi
{
    public async Task<PartySummary?> FindAsync(Guid partyId, CancellationToken cancellationToken) =>
        await repository.FindAsync(partyId, cancellationToken) is not { } party
            ? null
            : new PartySummary(
                party.Id, party.CompanyId, party.Kind, party.Identification, party.DisplayName, party.IsActive,
                [.. (await repository.ListRolesAsync(partyId, cancellationToken)).Where(r => r.IsActive).Select(r => r.Role)]);

    public async Task<IReadOnlyDictionary<Guid, PartyName>> GetNamesAsync(
        IReadOnlyCollection<Guid> partyIds, CancellationToken cancellationToken) =>
        (await repository.FindManyAsync([.. partyIds.Distinct()], cancellationToken))
            .ToDictionary(p => p.Id, p => new PartyName(p.Id, p.DisplayName, p.Identification));

    public async Task<IReadOnlyList<PartyTaxAttributeValue>> GetTaxAttributesAsync(
        Guid partyId, DateOnly date, CancellationToken cancellationToken) =>
    [
        .. (await repository.ListTaxAttributesAsync(partyId, cancellationToken))
            .Where(a => a.AppliesOn(date))
            .OrderBy(a => a.Key, StringComparer.Ordinal)
            .Select(a => new PartyTaxAttributeValue(a.Id, a.Key, a.Value, a.ValidFrom, a.ValidTo)),
    ];

    public async Task<IReadOnlyDictionary<Guid, IReadOnlyList<PartyTaxAttributeValue>>> ListTaxAttributesAsync(
        IReadOnlyCollection<Guid> partyIds, CancellationToken cancellationToken) =>
        (await repository.ListTaxAttributesAsync([.. partyIds.Distinct()], cancellationToken))
            .Where(a => !a.IsVoided)
            .GroupBy(a => a.PartyId)
            .ToDictionary(g => g.Key, Ordered);

    private static IReadOnlyList<PartyTaxAttributeValue> Ordered(IEnumerable<PartyTaxEntry> entries) =>
        [.. entries.OrderBy(a => a.Key, StringComparer.Ordinal).Select(a => new PartyTaxAttributeValue(a.Id, a.Key, a.Value, a.ValidFrom, a.ValidTo))];

    public async Task<PartyCredit?> GetCreditAsync(Guid partyId, CancellationToken cancellationToken) =>
        (await repository.ListRolesAsync(partyId, cancellationToken))
            .FirstOrDefault(r => r is { Role: PartyRoles.Customer, IsActive: true }) is { CreditLimit: { } limit, CreditCurrency: { } currency }
            ? new PartyCredit(limit, currency, await usage.GetUsedAsync(partyId, currency, cancellationToken))
            : null;

    public async Task<Guid?> GetPriceListIdAsync(Guid partyId, CancellationToken cancellationToken) =>
        (await repository.ListRolesAsync(partyId, cancellationToken))
            .FirstOrDefault(r => r is { Role: PartyRoles.Customer, IsActive: true })?.PriceListId;

    public async Task<Guid?> GetSalespersonIdAsync(Guid partyId, CancellationToken cancellationToken) =>
        (await repository.ListRolesAsync(partyId, cancellationToken))
            .FirstOrDefault(r => r is { Role: PartyRoles.Customer, IsActive: true })?.SalespersonId;

    public async Task<int?> GetPaymentTermDaysAsync(Guid partyId, string role, CancellationToken cancellationToken) =>
        (await repository.ListRolesAsync(partyId, cancellationToken))
            .FirstOrDefault(r => r.Role == role && r.IsActive)?.PaymentTermDays;

    public async Task<string?> FindDocumentEmailAsync(Guid partyId, CancellationToken cancellationToken) =>
        (await repository.ListContactsAsync(partyId, cancellationToken))
            .Where(c => c is { IsActive: true, Email: not null })
            .OrderByDescending(c => c.IsPrimary)
            .FirstOrDefault()?.Email;

    public async Task<string?> FindDocumentAddressAsync(Guid partyId, CancellationToken cancellationToken) =>
        (await repository.ListAddressesAsync(partyId, cancellationToken))
            .Where(a => a.IsActive)
            .OrderByDescending(a => a.IsPrimary)
            .FirstOrDefault()?.Line;
}
