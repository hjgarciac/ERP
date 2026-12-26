using System.Data.Common;
using Erp.BuildingBlocks.Messaging;
using Erp.Documents.Issuing;
using Erp.Documents.Model;
using Erp.Documents.States;
using Erp.Modules.Sales.Contracts;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Sales.Application;

/// <summary>Avisa que las ventas del día cambiaron, en la misma transacción del documento (los resúmenes se rehacen con el aviso).</summary>
internal sealed class SalesDayNotice(IIntegrationEventPublisher events) : IPreparedEffect, INumberedEffect
{
    public static bool Counts(DocumentTypeDefinition type) =>
        SalesDocumentTypes.IsBill(type.Code) || type.Code is SalesDocumentTypes.DebitNote or SalesDocumentTypes.CreditNote;

    /// <summary>Al anular, el documento ya tiene fecha; al emitir, la toma con el número.</summary>
    public Task<Result> ApplyAsync(Document document, DbTransaction transaction, CancellationToken cancellationToken) =>
        document.IssuedAt is null ? Task.FromResult(Result.Success()) : ApplyNumberedAsync(document, transaction, cancellationToken);

    public Task<Result> ApplyNumberedAsync(Document document, DbTransaction transaction, CancellationToken cancellationToken)
    {
        events.Publish(new SalesDayChanged(new SalesDay(document.CompanyId, document.BranchId, document.DocumentDate!.Value)));
        return Task.FromResult(Result.Success());
    }
}

internal sealed class SalesDayChangedEffect(IIntegrationEventPublisher events) : IDocumentEffect
{
    public bool AppliesTo(Document document, DocumentTypeDefinition type) => SalesDayNotice.Counts(type);

    public Task<Result<IPreparedEffect>> PrepareAsync(Document document, CancellationToken cancellationToken) =>
        Task.FromResult(Result.Success<IPreparedEffect>(new SalesDayNotice(events)));
}

internal sealed class SalesDayRevertedEffect(IIntegrationEventPublisher events) : IDocumentTransitionEffect
{
    public bool AppliesTo(Document document, DocumentTypeDefinition type, DocumentTrack track, DocumentTransition transition) =>
        SalesDayNotice.Counts(type) && track == DocumentTrack.Lifecycle && type.Lifecycle.FindState(transition.To)?.IsVoided == true;

    public Task<Result<IPreparedEffect>> PrepareAsync(Document document, DocumentTransition transition, CancellationToken cancellationToken) =>
        Task.FromResult(Result.Success<IPreparedEffect>(new SalesDayNotice(events)));
}
