using System.Data.Common;
using System.Globalization;
using Erp.BuildingBlocks.Parameters;
using Erp.Modules.Currencies.Contracts;
using Erp.Modules.Organization.Contracts;
using Erp.Modules.Receivables.Contracts;
using Erp.Modules.Receivables.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Receivables.Application;

/// <summary>
/// Partidas de los documentos que emiten ventas y compras, en la transacción de su emisión (ADR-0027). Con la política de saldo
/// indexado, un documento con moneda de referencia se lleva en esa moneda.
/// </summary>
internal sealed class ReceivablesLedger(
    ILedgerWriters writers, IParameters parameters, ICurrenciesApi currencies, IOrganizationDirectory organization) : IReceivablesLedger
{
    public async Task<Result> RegisterAsync(LedgerEntry entry, DbTransaction transaction, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(transaction);
        if (entry.Amount <= 0)
        {
            // Una factura de valor cero no deja nada por cobrar.
            return Result.Success();
        }

        var item = await ItemOfAsync(entry, cancellationToken);
        var ledger = writers.On(transaction, cancellationToken);
        if (await ledger.LockBySourceAsync(entry.SourceId) is not null)
        {
            return Result.Failure(ReceivablesErrors.DuplicateItem);
        }

        await ledger.InsertItemAsync(item);
        if (entry.Settles is not { } settled || entry.Nature != LedgerNature.Credit)
        {
            return Result.Success();
        }

        // La nota crédito salda lo que deba su factura (en la misma moneda); lo que sobre queda a favor del tercero.
        var charge = await ledger.LockBySourceAsync(settled);
        var credit = (await ledger.LockItemsAsync([item.Id]))[item.Id];
        if (charge is null || charge.Cancelled || charge.Nature != LedgerNature.Charge || charge.Side != credit.Side ||
            charge.PartyId != credit.PartyId || charge.Currency != credit.Currency || charge.Balance <= 0)
        {
            return Result.Success();
        }

        var amount = Math.Min(charge.Balance, credit.Balance);
        var amounts = LedgerMath.Allocate(credit.Side, charge.ToBalance(), credit.ToBalance(), amount, amount);
        await ledger.InsertAllocationAsync(charge, credit, amounts, entry.DocumentDate, null, automatic: true);
        return Result.Success();
    }

    public async Task<Result> CancelAsync(Guid sourceId, DbTransaction transaction, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        var ledger = writers.On(transaction, cancellationToken);
        var item = await ledger.LockBySourceAsync(sourceId);
        if (item is null || item.Cancelled)
        {
            return Result.Success();
        }

        var allocations = await ledger.AllocationsOfAsync(item.Id, activeOnly: true);
        if (allocations.Where(a => !a.Automatic).Select(a => a.Id).ToList() is { Count: > 0 } manual)
        {
            return Result.Failure(ReceivablesErrors.HasApplications
                .With("applications", string.Join(',', manual.Select(id => id.ToString("D", CultureInfo.InvariantCulture)))));
        }

        if (allocations.Count > 0)
        {
            var today = (await organization.FindBranchAsync(item.BranchId, cancellationToken))?.Today ?? item.DocumentDate;
            await ledger.LockItemsAsync(allocations.SelectMany(a => new[] { a.ChargeItemId, a.CreditItemId }));
            foreach (var allocation in allocations)
            {
                await ledger.ReverseAllocationAsync(allocation, today, null);
            }
        }

        await ledger.CancelItemAsync(item.Id);
        return Result.Success();
    }

    private async Task<NewItem> ItemOfAsync(LedgerEntry entry, CancellationToken cancellationToken)
    {
        var installments = entry.Installments.Count > 0 && entry.Nature == LedgerNature.Charge
            ? entry.Installments
            : [new LedgerInstallment(1, entry.DocumentDate, entry.Amount)];
        var (currency, amount, indexed) = (entry.Currency, entry.Amount, false);
        if (entry is { ReferenceCurrency: { } reference, ReferenceAmount: > 0 } && reference != entry.Currency &&
            await parameters.GetAsync(ReceivablesParameters.IndexedBalance, ParameterScope.Tenant, cancellationToken))
        {
            var decimals = (await currencies.FindAsync(reference, cancellationToken))?.DecimalPlaces ?? 2;
            (currency, amount, indexed) = (reference, entry.ReferenceAmount.Value, true);
            installments = LedgerMath.Rescale(installments, amount, decimals);
        }

        return new NewItem(
            Guid.CreateVersion7(),
            entry.CompanyId,
            entry.BranchId,
            entry.PartyId,
            entry.Side,
            entry.Nature,
            entry.SourceType,
            entry.SourceId,
            entry.Number,
            entry.DocumentDate,
            installments.Max(i => i.DueDate),
            currency,
            amount,
            entry.BaseCurrency,
            entry.BaseAmount,
            indexed,
            indexed ? entry.Currency : null,
            entry.Nature == LedgerNature.Charge ? installments : []);
    }
}
