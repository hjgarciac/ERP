using System.Data.Common;
using Erp.Documents;
using Erp.Documents.Issuing;
using Erp.Documents.Model;
using Erp.Documents.States;
using Erp.Modules.Sales.Contracts;
using Erp.Modules.Sales.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Sales.Application;

/// <summary>Libro de comisiones.</summary>
internal interface ICommissionLedger
{
    /// <summary>El porcentaje del vendedor ese día o, si no tiene uno propio, el general; <c>null</c> si no hay ninguno.</summary>
    Task<decimal?> FindPercentAsync(Guid companyId, Guid salespersonId, DateOnly date, CancellationToken cancellationToken);

    /// <summary>Lo que dejó el documento al emitirse; <c>null</c> si no comisionó.</summary>
    Task<CommissionEntry?> FindIssuedAsync(Guid documentId, CancellationToken cancellationToken);

    /// <summary>Se guarda con el documento, en su misma transacción.</summary>
    void Add(CommissionEntry entry);
}

/// <summary>
/// La comisión se gana al facturar (ADR-0037): las facturas, los tiquetes y las notas débito suman; las notas crédito restan. Las notas
/// usan el vendedor y el porcentaje de su factura, aunque ya hayan cambiado. Recibir mercancía devuelta no hace nada: su nota ya restó.
/// </summary>
internal sealed class CommissionEffect(ISalesStore details, ICommissionLedger ledger, IBranchCalendar calendar) : IDocumentEffect
{
    public static bool Counts(DocumentTypeDefinition type) =>
        SalesDocumentTypes.IsBill(type.Code) || type.Code is SalesDocumentTypes.DebitNote or SalesDocumentTypes.CreditNote;

    public bool AppliesTo(Document document, DocumentTypeDefinition type) => Counts(type);

    public async Task<Result<IPreparedEffect>> PrepareAsync(Document document, CancellationToken cancellationToken)
    {
        var parts = await details.GetAsync(document.Id, cancellationToken);
        if (parts.Correction is { } correction)
        {
            var original = await ledger.FindIssuedAsync(correction.InvoiceId, cancellationToken);
            return Result.Success<IPreparedEffect>(new Record(ledger, original?.SalespersonId, original?.Percent ?? 0));
        }

        if (parts.Terms?.SalespersonId is not { } salesperson)
        {
            return Result.Success<IPreparedEffect>(new Record(ledger, null, 0));
        }

        if ((document.DocumentDate ?? (await calendar.NowAsync(document.BranchId, cancellationToken))?.Date) is not { } date)
        {
            return Result.Failure<IPreparedEffect>(DocumentErrors.BranchNotFound);
        }

        var percent = await ledger.FindPercentAsync(document.CompanyId, salesperson, date, cancellationToken);
        return Result.Success<IPreparedEffect>(new Record(ledger, salesperson, percent ?? 0));
    }

    /// <param name="percent">Con 0 no comisiona: no queda movimiento.</param>
    private sealed class Record(ICommissionLedger ledger, Guid? salespersonId, decimal percent) : IPreparedEffect, INumberedEffect
    {
        public Task<Result> ApplyAsync(Document document, DbTransaction transaction, CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success());

        public Task<Result> ApplyNumberedAsync(Document document, DbTransaction transaction, CancellationToken cancellationToken)
        {
            if (salespersonId is { } salesperson && percent > 0)
            {
                ledger.Add(CommissionEntry.For(document, salesperson, percent, document.DocumentType == SalesDocumentTypes.CreditNote));
            }

            return Task.FromResult(Result.Success());
        }
    }
}

/// <summary>Anular un documento compensa exactamente lo que dejó, con la fecha de hoy: lo de los meses anteriores no cambia.</summary>
internal sealed class CommissionReversalEffect(ICommissionLedger ledger, IBranchCalendar calendar) : IDocumentTransitionEffect
{
    public bool AppliesTo(Document document, DocumentTypeDefinition type, DocumentTrack track, DocumentTransition transition) =>
        CommissionEffect.Counts(type) && track == DocumentTrack.Lifecycle && type.Lifecycle.FindState(transition.To)?.IsVoided == true;

    public async Task<Result<IPreparedEffect>> PrepareAsync(Document document, DocumentTransition transition, CancellationToken cancellationToken)
    {
        var entry = await ledger.FindIssuedAsync(document.Id, cancellationToken);
        var today = entry is null ? null : (await calendar.NowAsync(document.BranchId, cancellationToken))?.Date;
        return entry is not null && today is null
            ? Result.Failure<IPreparedEffect>(DocumentErrors.BranchNotFound)
            : Result.Success<IPreparedEffect>(new Reversal(ledger, entry, today ?? default));
    }

    private sealed class Reversal(ICommissionLedger ledger, CommissionEntry? entry, DateOnly date) : IPreparedEffect
    {
        public Task<Result> ApplyAsync(Document document, DbTransaction transaction, CancellationToken cancellationToken)
        {
            if (entry is not null)
            {
                ledger.Add(entry.Reverse(date));
            }

            return Task.FromResult(Result.Success());
        }
    }
}
