using System.Data.Common;
using Erp.Documents;
using Erp.Documents.Issuing;
using Erp.Documents.Model;
using Erp.Documents.States;
using Erp.Modules.Receivables.Contracts;
using Erp.Modules.Sales.Contracts;
using Erp.Modules.Sales.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Sales.Application;

/// <summary>
/// Al emitir una factura o nota débito queda en cartera lo que el cliente debe, con sus vencimientos; una nota crédito queda como
/// saldo a favor que se aplica sola a su factura. Se registra con el número ya asignado, en la misma transacción.
/// </summary>
internal sealed class ReceivableItemEffect(ISalesStore details, IDocumentCurrencies currencies, IBranchCalendar calendar, IReceivablesLedger ledger)
    : IDocumentEffect
{
    public bool AppliesTo(Document document, DocumentTypeDefinition type) =>
        SalesDocumentTypes.IsBill(type.Code) || type.Code is SalesDocumentTypes.DebitNote or SalesDocumentTypes.CreditNote;

    public async Task<Result<IPreparedEffect>> PrepareAsync(Document document, CancellationToken cancellationToken)
    {
        var parts = await details.GetAsync(document.Id, cancellationToken);
        var currency = await currencies.FindAsync(document.CurrencyCode, cancellationToken);
        var date = document.DocumentDate ?? (await calendar.NowAsync(document.BranchId, cancellationToken))?.Date;
        if (currency is null || date is null)
        {
            return Result.Failure<IPreparedEffect>(currency is null ? DocumentErrors.CurrencyUnknown : DocumentErrors.BranchNotFound);
        }

        var credit = document.DocumentType == SalesDocumentTypes.CreditNote;
        var schedule = credit
            ? []
            : (parts.Terms?.Payment ?? PaymentTerms.Cash)
                .Schedule(date.Value, document.PayableTotal, currency.Currency.DecimalPlaces, currency.Currency.Rounding)
                .Select(s => new LedgerInstallment(s.Number, s.DueDate, s.Amount))
                .ToList();

        // Escenario bimonetario: lo que vale en la moneda de referencia, por si la política de saldo indexado lo pide.
        decimal? referenceAmount = null;
        if (document.ReferenceCurrencyCode is { } reference && document.ReferenceTotal is { } referenceTotal && document.Total != 0)
        {
            var decimals = (await currencies.FindAsync(reference, cancellationToken))?.Currency.DecimalPlaces ?? 2;
            referenceAmount = decimal.Round(referenceTotal * document.PayableTotal / document.Total, decimals, MidpointRounding.AwayFromZero);
        }

        return Result.Success<IPreparedEffect>(new Prepared(ledger, date.Value, schedule, credit ? parts.Correction?.InvoiceId : null, referenceAmount));
    }

    private sealed class Prepared(
        IReceivablesLedger ledger, DateOnly date, IReadOnlyList<LedgerInstallment> schedule, Guid? settles, decimal? referenceAmount)
        : IPreparedEffect, INumberedEffect
    {
        public Task<Result> ApplyAsync(Document document, DbTransaction transaction, CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success());

        public Task<Result> ApplyNumberedAsync(Document document, DbTransaction transaction, CancellationToken cancellationToken) =>
            ledger.RegisterAsync(
                new LedgerEntry(
                    document.Id,
                    document.DocumentType,
                    document.NumberText,
                    LedgerSide.Receivable,
                    document.DocumentType == SalesDocumentTypes.CreditNote ? LedgerNature.Credit : LedgerNature.Charge,
                    document.CompanyId,
                    document.BranchId,
                    document.PartyId!.Value,
                    document.DocumentDate ?? date,
                    document.CurrencyCode,
                    document.PayableTotal,
                    document.BaseCurrencyCode,
                    decimal.Round(document.PayableTotal * document.ExchangeRate, 4, MidpointRounding.AwayFromZero),
                    schedule)
                {
                    Settles = settles,
                    ReferenceCurrency = referenceAmount is null ? null : document.ReferenceCurrencyCode,
                    ReferenceAmount = referenceAmount,
                },
                transaction,
                cancellationToken);
    }
}

/// <summary>Anular una factura o nota la saca de cartera (si una nota crédito ya se había aplicado sola, se desaplica).</summary>
internal sealed class CancelReceivableItemEffect(IReceivablesLedger ledger) : IDocumentTransitionEffect
{
    public bool AppliesTo(Document document, DocumentTypeDefinition type, DocumentTrack track, DocumentTransition transition) =>
        (SalesDocumentTypes.IsBill(type.Code) || type.Code is SalesDocumentTypes.DebitNote or SalesDocumentTypes.CreditNote)
        && track == DocumentTrack.Lifecycle
        && type.Lifecycle.FindState(transition.To)?.IsVoided == true;

    public Task<Result<IPreparedEffect>> PrepareAsync(Document document, DocumentTransition transition, CancellationToken cancellationToken) =>
        Task.FromResult(Result.Success<IPreparedEffect>(new Cancel(ledger)));

    private sealed class Cancel(IReceivablesLedger ledger) : IPreparedEffect
    {
        public Task<Result> ApplyAsync(Document document, DbTransaction transaction, CancellationToken cancellationToken) =>
            ledger.CancelAsync(document.Id, transaction, cancellationToken);
    }
}

/// <summary>Sin el módulo de cartera no hay a dónde llevar las partidas (la cartera lo reemplaza).</summary>
internal sealed class NoReceivablesLedger : IReceivablesLedger
{
    public Task<Result> RegisterAsync(LedgerEntry entry, DbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult(Result.Success());

    public Task<Result> CancelAsync(Guid sourceId, DbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult(Result.Success());
}
