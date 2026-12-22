using Erp.Modules.Organization.Contracts;
using Erp.Modules.Receivables.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Receivables.Application;

/// <summary>Resultado de revaluar: la revaluación al cierre y su reverso al día siguiente.</summary>
internal sealed record RevaluationRun(Guid RevaluationId, Guid ReversalId, int Lines, decimal Difference);

/// <summary>
/// Revaluación de los saldos abiertos en moneda extranjera a una fecha de cierre (diferencia no realizada): cada partida se
/// valora con la tasa de ese día y la diferencia con su valor en libros se registra; al día siguiente (inicio del periodo
/// siguiente) se reversa entera, para que el pago posterior reconozca la diferencia realizada contra el valor original.
/// </summary>
internal sealed class RevaluationsService(ILedgerWriters writers, LedgerRates rates, IOrganizationDirectory organization)
{
    public async Task<Result<RevaluationRun>> RunAsync(Guid companyId, DateOnly asOf, CancellationToken cancellationToken)
    {
        var companies = await organization.ListCompaniesAsync(cancellationToken);
        if (!companies.Contains(companyId))
        {
            return Result.Failure<RevaluationRun>(ReceivablesErrors.CompanyNotFound);
        }

        return await writers.InTransactionAsync<RevaluationRun>(
            async (ledger, _) =>
            {
                await ledger.LockCompanyAsync(companyId);
                if (await ledger.RevaluationExistsAsync(companyId, asOf))
                {
                    return Result.Failure<RevaluationRun>(ReceivablesErrors.RevaluationExists.With("date", asOf));
                }

                var items = await ledger.LockForeignOpenItemsAsync(companyId, asOf);
                var applied = await ledger.AppliedAsOfAsync([.. items.Select(i => i.Id)], asOf);
                var lines = new List<NewRevaluationLine>();
                var closingRates = new Dictionary<string, (decimal Rate, Guid? RateId)>(StringComparer.Ordinal);
                // Sin partidas no se conoce la moneda de la empresa: ISO 4217 reserva XXX para "sin moneda".
                var baseCurrency = items.FirstOrDefault()?.BaseCurrency ?? "XXX";
                foreach (var item in items.Where(i => i.BaseCurrency == baseCurrency))
                {
                    var (done, doneBase) = applied.GetValueOrDefault(item.Id);
                    var balance = new ItemBalance(item.Amount, done, item.BaseAmount, doneBase);
                    if (balance.Balance <= 0)
                    {
                        continue;
                    }

                    if (!closingRates.TryGetValue(item.Currency, out var closing))
                    {
                        var found = await rates.ConvertAsync(1m, item.Currency, baseCurrency, asOf, 10, cancellationToken);
                        if (found.IsFailure)
                        {
                            return Result.Failure<RevaluationRun>(found.Error);
                        }

                        closing = (found.Value.Rate, found.Value.RateId);
                        closingRates[item.Currency] = closing;
                    }

                    var (revalued, difference) = LedgerMath.Revalue(item.Side, item.Nature, balance, closing.Rate);
                    lines.Add(new NewRevaluationLine(
                        item.Id, item.PartyId, item.Side, item.Nature, item.Currency, balance.Balance, closing.Rate, closing.RateId,
                        balance.CarriedBase, revalued, difference));
                }

                var revaluationId = Guid.CreateVersion7();
                var reversalId = Guid.CreateVersion7();
                await ledger.InsertRevaluationAsync(revaluationId, companyId, false, asOf, null, baseCurrency, lines);
                await ledger.InsertRevaluationAsync(
                    reversalId, companyId, true, asOf.AddDays(1), revaluationId, baseCurrency,
                    [.. lines.Select(l => l with { CarriedBase = l.RevaluedBase, RevaluedBase = l.CarriedBase, Difference = -l.Difference })]);
                return Result.Success(new RevaluationRun(revaluationId, reversalId, lines.Count, lines.Sum(l => l.Difference)));
            },
            cancellationToken);
    }
}
