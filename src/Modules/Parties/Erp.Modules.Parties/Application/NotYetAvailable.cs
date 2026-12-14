using Erp.Modules.Parties.Contracts;

namespace Erp.Modules.Parties.Application;

/// <summary>Mientras ningún módulo lleve la cartera.</summary>
internal sealed class NoPartyCreditUsage : IPartyCreditUsage
{
    public Task<decimal> GetUsedAsync(Guid partyId, string currency, CancellationToken cancellationToken) => Task.FromResult(0m);
}

/// <summary>Mientras ningún módulo tenga listas de precios.</summary>
internal sealed class NoPriceLists : IPriceListDirectory
{
    public Task<IReadOnlyList<PriceListRef>> ListAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<PriceListRef>>([]);
}
