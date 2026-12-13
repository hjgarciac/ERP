using Erp.BuildingBlocks.Pagination;
using Erp.Modules.Currencies.Contracts;

namespace Erp.Modules.Currencies.Application;

/// <summary>Mientras ningún módulo emita documentos.</summary>
internal sealed class NoExchangeRateUsage : IExchangeRateUsage
{
    public Task<CursorPage<RateDocument>> ListIssuedDocumentsAsync(Guid rateId, PageRequest page, CancellationToken cancellationToken) =>
        Task.FromResult(new CursorPage<RateDocument>([], null));
}
