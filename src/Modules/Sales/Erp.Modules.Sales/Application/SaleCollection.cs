using System.Data.Common;
using Erp.Documents;
using Erp.Documents.Issuing;
using Erp.Documents.Model;
using Erp.Documents.States;
using Erp.Modules.Receivables.Contracts;
using Erp.Modules.Sales.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Sales.Application;

/// <summary>Lo que el cliente paga por la venta que se emite en esta petición, y el recibo que quedó (ADR-0034).</summary>
internal sealed class SaleCollection
{
    /// <summary><c>null</c> = la venta se emite sin cobrarla.</summary>
    public IReadOnlyList<CollectedPayment>? Payments { get; set; }

    public CollectedReceipt? Receipt { get; set; }
}

/// <summary>
/// Cobra la venta al emitirla. Se registra después de <see cref="ReceivableItemEffect"/>: el recibo salda la partida que aquel acaba
/// de dejar en cartera.
/// </summary>
internal sealed class CollectionEffect(SaleCollection collection, IDocumentReceiptsApi receipts) : IDocumentEffect
{
    public bool AppliesTo(Document document, DocumentTypeDefinition type) => collection.Payments is not null;

    public async Task<Result<IPreparedEffect>> PrepareAsync(Document document, CancellationToken cancellationToken)
    {
        var prepared = await receipts.PrepareAsync(
            new DocumentReceipt(document.BranchId, document.PartyId!.Value, document.CurrencyCode, document.PayableTotal, collection.Payments!),
            cancellationToken);
        return prepared.IsSuccess
            ? Result.Success<IPreparedEffect>(new Prepared(collection, prepared.Value))
            : Result.Failure<IPreparedEffect>(prepared.Error);
    }

    private sealed class Prepared(SaleCollection collection, IPreparedReceipt receipt) : IPreparedEffect, INumberedEffect
    {
        /// <summary>Antes del consecutivo de la venta.</summary>
        public Task<Result> ApplyAsync(Document document, DbTransaction transaction, CancellationToken cancellationToken) =>
            receipt.TakeCashSessionAsync(transaction, cancellationToken);

        public async Task<Result> ApplyNumberedAsync(Document document, DbTransaction transaction, CancellationToken cancellationToken)
        {
            var collected = await receipt.CollectAsync(document.Id, transaction, cancellationToken);
            if (collected.IsFailure)
            {
                return Result.Failure(collected.Error);
            }

            collection.Receipt = collected.Value;
            return Result.Success();
        }
    }
}

/// <summary>Sin el módulo de cartera no hay con qué cobrar (la cartera lo reemplaza).</summary>
internal sealed class NoDocumentReceipts : IDocumentReceiptsApi
{
    public Task<Result<IPreparedReceipt>> PrepareAsync(DocumentReceipt receipt, CancellationToken cancellationToken) =>
        Task.FromResult(Result.Failure<IPreparedReceipt>(SalesErrors.CollectionNotAllowed));
}
