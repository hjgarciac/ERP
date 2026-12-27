using System.Data.Common;
using Erp.BuildingBlocks.Authorization;
using Erp.Modules.Receivables.Contracts;
using Erp.Modules.Receivables.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Receivables.Application;

/// <summary>El recibo de una venta de contado, en la transacción que la emite (ADR-0034).</summary>
internal sealed class DocumentReceipts(PaymentsService payments, ILedgerWriters writers, IAccessControl access) : IDocumentReceiptsApi
{
    public async Task<Result<IPreparedReceipt>> PrepareAsync(DocumentReceipt receipt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        var allowed = await access.AuthorizeAsync(
            ReceivablesPermissions.ReceiptCreate, ReceivablesAccess.Branch(receipt.BranchId), cancellationToken);
        if (allowed.IsFailure)
        {
            return Result.Failure<IPreparedReceipt>(allowed.Error);
        }

        // Con fecha de hoy aunque el documento lleve otra: es cuando entra la plata.
        var prepared = await payments.PrepareAsync(
            new PaymentInput(
                PaymentKind.Receipt, receipt.BranchId, receipt.PartyId, receipt.Currency, null,
                [.. receipt.Payments.Select(p => new PaymentLineInput(p.Method, p.Amount, p.Currency, p.Rate, p.Reference))],
                [], null),
            cancellationToken);
        if (prepared.IsFailure)
        {
            return Result.Failure<IPreparedReceipt>(prepared.Error);
        }

        return prepared.Value.Total == receipt.Amount
            ? Result.Success<IPreparedReceipt>(new Prepared(payments, writers, prepared.Value))
            : Result.Failure<IPreparedReceipt>(Mismatch(receipt.Amount, prepared.Value.Total));
    }

    private static Error Mismatch(decimal expected, decimal received) =>
        ReceivablesErrors.TotalMismatch.With("expected", expected).With("received", received);

    private sealed class Prepared(PaymentsService payments, ILedgerWriters writers, PreparedPayment payment) : IPreparedReceipt
    {
        private DbTransaction? _transaction;
        private Guid? _session;

        public async Task<Result> TakeCashSessionAsync(DbTransaction transaction, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(transaction);
            var session = await PaymentsService.TakeCashSessionAsync(payment, writers.On(transaction, cancellationToken));
            if (session.IsFailure)
            {
                return Result.Failure(session.Error);
            }

            (_transaction, _session) = (transaction, session.Value);
            return Result.Success();
        }

        public async Task<Result<CollectedReceipt>> CollectAsync(Guid documentId, DbTransaction transaction, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(transaction);
            if (!ReferenceEquals(_transaction, transaction))
            {
                throw new InvalidOperationException("El turno de caja se toma antes, en la misma transacción en que se cobra.");
            }

            var ledger = writers.On(transaction, cancellationToken);
            var charge = await ledger.LockBySourceAsync(documentId);
            if (charge is null)
            {
                return Result.Failure<CollectedReceipt>(ReceivablesErrors.ItemNotFound);
            }

            if ((charge.DocumentCurrency ?? charge.Currency) != payment.Currency.Code)
            {
                return Result.Failure<CollectedReceipt>(ReceivablesErrors.ItemMismatch.With("item", charge.Id));
            }

            if (charge.Currency == payment.Currency.Code && charge.Balance != payment.Total)
            {
                return Result.Failure<CollectedReceipt>(Mismatch(charge.Balance, payment.Total));
            }

            // Los dos importes van fijos: con saldo indexado, convertir de nuevo dejaría centavos debiendo o a favor.
            return await payments.RegisterAsync(
                payment, _session, [new ApplicationInput(charge.Id, charge.Balance, payment.Total)], ledger, transaction, cancellationToken);
        }
    }
}
