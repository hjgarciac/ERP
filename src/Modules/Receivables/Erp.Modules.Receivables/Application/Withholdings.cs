using Erp.BuildingBlocks.Menu;
using Erp.Localization.Abstractions.Taxes;
using Erp.Modules.Organization.Contracts;
using Erp.Modules.Parties.Contracts;
using Erp.Modules.Receivables.Contracts;
using Erp.Modules.Receivables.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Receivables.Application;

/// <param name="ItemId">Partida de la factura o nota débito.</param>
/// <param name="TaxBase">Sobre qué se retuvo, en la moneda de la empresa.</param>
/// <param name="Amount">Lo retenido, en la moneda de la empresa.</param>
internal sealed record WithholdingLineInput(Guid ItemId, decimal TaxBase, decimal Amount);

internal sealed record WithholdingInput(
    Guid BranchId, Guid PartyId, string TaxCode, string Number, DateOnly CertificateDate, IReadOnlyList<WithholdingLineInput> Lines, string? Notes);

/// <summary>Los comprobantes recibidos, en la misma transacción que la cartera (<see cref="ILedgerWriters.InTransactionAsync"/>).</summary>
internal interface IWithholdingStore
{
    /// <summary>Guarda el comprobante; falla si el cliente ya tiene otro vigente de esa retención con ese número.</summary>
    Task<Result> AddAsync(WithholdingReceived withholding, IReadOnlyList<WithholdingReceivedLine> lines, CancellationToken cancellationToken);

    /// <summary>Lo bloquea hasta el final de la transacción en curso y lo lee; <c>null</c> si no existe.</summary>
    Task<WithholdingReceived?> LockAsync(Guid id, CancellationToken cancellationToken);

    Task SaveAsync(CancellationToken cancellationToken);
}

/// <summary>Registra y anula los comprobantes de retención que entregan los clientes: abonan sus facturas sin que entre dinero (ADR-0040).</summary>
internal sealed class WithholdingsService(
    ILedgerWriters writers, IWithholdingStore store, LedgerRates rates, Allocator allocator, IOrganizationDirectory organization, IPartiesApi parties,
    IWithholdingCertificates certificates)
{
    public async Task<Result<Guid>> RegisterAsync(WithholdingInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (await organization.FindBranchAsync(input.BranchId, cancellationToken) is not { IsActive: true } branch)
        {
            return Result.Failure<Guid>(ReceivablesErrors.BranchNotFound);
        }

        if (!await certificates.UsesAsync(branch.CompanyId, input.TaxCode, cancellationToken))
        {
            return Result.Failure<Guid>(ReceivablesErrors.WithholdingTaxInvalid.With("taxCode", input.TaxCode));
        }

        if (await parties.FindAsync(input.PartyId, cancellationToken) is not { IsActive: true } party ||
            !party.Roles.Contains(PartyRoles.Customer) || (party.CompanyId is { } own && own != branch.CompanyId))
        {
            return Result.Failure<Guid>(ReceivablesErrors.PartyInvalid.With("role", PartyRoles.Customer));
        }

        if (input.CertificateDate > branch.Today)
        {
            return Result.Failure<Guid>(ReceivablesErrors.WithholdingDateInvalid);
        }

        if (await rates.CurrencyAsync(branch.CompanyBaseCurrency, cancellationToken) is not { } currency)
        {
            return Result.Failure<Guid>(ReceivablesErrors.CurrencyUnknown.With("currency", branch.CompanyBaseCurrency));
        }

        for (var i = 0; i < input.Lines.Count; i++)
        {
            var (_, taxBase, amount) = input.Lines[i];
            if (amount <= 0 || amount > taxBase || decimal.Round(amount, currency.DecimalPlaces) != amount ||
                decimal.Round(taxBase, currency.DecimalPlaces) != taxBase)
            {
                return Result.Failure<Guid>(ReceivablesErrors.WithholdingAmountInvalid.With("line", i + 1));
            }
        }

        var total = input.Lines.Sum(l => l.Amount);
        var (id, itemId, today) = (Guid.CreateVersion7(), Guid.CreateVersion7(), branch.Today);
        var number = input.Number.Trim();
        return await writers.InTransactionAsync<Guid>(
            async (ledger, _) =>
            {
                await ledger.InsertItemAsync(new NewItem(
                    itemId, branch.CompanyId, branch.Id, input.PartyId, LedgerSide.Receivable, LedgerNature.Credit, ReceivablesNames.WithholdingReceived,
                    id, number, today, today, currency.Code, total, currency.Code, total, false, null, []));

                // Antes de tocar las facturas: dos personas que registran el mismo comprobante se esperan aquí, y la segunda no lo duplica.
                var added = await store.AddAsync(
                    WithholdingReceived.Create(
                        id, branch.CompanyId, branch.Id, input.PartyId, input.TaxCode, number, input.CertificateDate, today, currency.Code, total,
                        itemId, string.IsNullOrWhiteSpace(input.Notes) ? null : input.Notes.Trim()),
                    [.. input.Lines.Select((l, i) => WithholdingReceivedLine.Create(id, i + 1, l.ItemId, l.TaxBase, l.Amount))],
                    cancellationToken);
                if (added.IsFailure)
                {
                    return Result.Failure<Guid>(added.Error);
                }

                var locked = await ledger.LockItemsAsync([itemId, .. input.Lines.Select(l => l.ItemId)]);

                // En una factura en otra moneda, lo retenido se convierte con la tasa de hoy, como un pago en la moneda de la empresa.
                var plan = await allocator.PlanAsync(
                    locked[itemId], [.. input.Lines.Select(l => new ApplicationInput(l.ItemId, null, l.Amount))], locked, today, cancellationToken);
                if (plan.IsFailure)
                {
                    return Result.Failure<Guid>(plan.Error);
                }

                foreach (var (charge, credit, amounts) in plan.Value)
                {
                    await ledger.InsertAllocationAsync(charge, credit, amounts, today, null, automatic: false);
                }

                return Result.Success(id);
            },
            cancellationToken);
    }

    /// <summary>Lo deja sin efecto: sus facturas vuelven a deber lo que abonó, con fecha de hoy.</summary>
    public Task<Result<Guid>> VoidAsync(Guid id, string reason, CancellationToken cancellationToken) =>
        writers.InTransactionAsync<Guid>(
            async (ledger, _) =>
            {
                if (await store.LockAsync(id, cancellationToken) is not { } withholding)
                {
                    return Result.Failure<Guid>(ReceivablesErrors.WithholdingNotFound);
                }

                if (withholding.IsVoided)
                {
                    return Result.Failure<Guid>(ReceivablesErrors.WithholdingVoided);
                }

                var today = (await organization.FindBranchAsync(withholding.BranchId, cancellationToken))?.Today ?? withholding.PostingDate;

                // Las partidas primero y en orden, como quien aplica o desaplica a la vez; después, lo que de verdad sigue aplicado.
                var known = await ledger.AllocationItemsAsync(withholding.OpenItemId);
                await ledger.LockItemsAsync([withholding.OpenItemId, .. known]);
                foreach (var allocation in await ledger.AllocationsOfAsync(withholding.OpenItemId, activeOnly: true))
                {
                    await ledger.ReverseAllocationAsync(allocation, today, reason);
                }

                await ledger.CancelItemAsync(withholding.OpenItemId);
                withholding.Void(today, ledger.Now, ledger.UserId, reason.Trim());
                await store.SaveAsync(cancellationToken);
                return Result.Success(id);
            },
            cancellationToken);
}

/// <summary>El menú solo los muestra si alguna empresa del tenant los recibe.</summary>
internal sealed class WithholdingsMenuCondition(IWithholdingCertificates certificates) : IMenuCondition
{
    public const string Item = "receivables.withholdings";

    public IReadOnlyCollection<string> Items { get; } = [Item];

    public Task<bool> IsMetAsync(CancellationToken cancellationToken) => certificates.AreUsedAsync(cancellationToken);
}
