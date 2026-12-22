using System.Data.Common;
using Erp.Documents;
using Erp.Documents.Issuing;
using Erp.Documents.Model;
using Erp.Documents.States;
using Erp.Modules.Parties.Contracts;
using Erp.Modules.Purchasing.Contracts;
using Erp.Modules.Receivables.Contracts;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Purchasing.Application;

/// <summary>
/// Al emitir una factura de proveedor (o un documento soporte) queda en cuentas por pagar, con vencimiento a los días de pago del proveedor contados desde
/// la fecha de su factura; una nota crédito queda como saldo a favor que se aplica sola a la factura que corrige.
/// </summary>
internal sealed class PayableItemEffect(IPurchasingStore store, IPartiesApi parties, IBranchCalendar calendar, IReceivablesLedger ledger)
    : IDocumentEffect
{
    public bool AppliesTo(Document document, DocumentTypeDefinition type) =>
        PurchasingDocumentTypes.IsBill(type.Code) || type.Code == PurchasingDocumentTypes.CreditNote;

    public async Task<Result<IPreparedEffect>> PrepareAsync(Document document, CancellationToken cancellationToken)
    {
        var reference = (await store.GetAsync(document.Id, cancellationToken)).Reference;
        var date = document.DocumentDate ?? (await calendar.NowAsync(document.BranchId, cancellationToken))?.Date;
        if (date is null)
        {
            return Result.Failure<IPreparedEffect>(DocumentErrors.BranchNotFound);
        }

        if (document.DocumentType == PurchasingDocumentTypes.CreditNote)
        {
            return Result.Success<IPreparedEffect>(new Prepared(ledger, date.Value, [], reference?.CorrectedDocumentId));
        }

        var days = document.PartyId is { } supplier ? await parties.GetPaymentTermDaysAsync(supplier, PartyRoles.Supplier, cancellationToken) : null;
        var due = (reference?.SupplierDate ?? date.Value).AddDays(days ?? 0);
        return Result.Success<IPreparedEffect>(new Prepared(ledger, date.Value, [new LedgerInstallment(1, due, document.PayableTotal)], null));
    }

    private sealed class Prepared(IReceivablesLedger ledger, DateOnly date, IReadOnlyList<LedgerInstallment> schedule, Guid? settles)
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
                    LedgerSide.Payable,
                    document.DocumentType == PurchasingDocumentTypes.CreditNote ? LedgerNature.Credit : LedgerNature.Charge,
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
                },
                transaction,
                cancellationToken);
    }
}

/// <summary>Anular una factura o nota de proveedor la saca de cuentas por pagar.</summary>
internal sealed class CancelPayableItemEffect(IReceivablesLedger ledger) : IDocumentTransitionEffect
{
    public bool AppliesTo(Document document, DocumentTypeDefinition type, DocumentTrack track, DocumentTransition transition) =>
        (PurchasingDocumentTypes.IsBill(type.Code) || type.Code == PurchasingDocumentTypes.CreditNote)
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
internal sealed class NoPayablesLedger : IReceivablesLedger
{
    public Task<Result> RegisterAsync(LedgerEntry entry, DbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult(Result.Success());

    public Task<Result> CancelAsync(Guid sourceId, DbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult(Result.Success());
}
