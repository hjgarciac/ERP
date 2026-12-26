using Erp.BuildingBlocks.Parameters;
using Erp.Localization.Abstractions.Companies;
using Erp.Localization.Abstractions.Packages;
using Erp.Localization.Abstractions.Taxes;
using Erp.Modules.Currencies.Contracts;
using Erp.Modules.Organization.Contracts;
using Erp.Modules.Parties.Contracts;
using Erp.Modules.Receivables.Contracts;
using Erp.Modules.Receivables.Domain;
using Erp.Modules.Rules.Contracts;
using Erp.Rules;
using Erp.SharedKernel.Results;
using Erp.SharedKernel.ValueObjects;

namespace Erp.Modules.Receivables.Application;

/// <summary>Un medio de pago del recibo.</summary>
/// <param name="Currency"><c>null</c> = la del recibo. Otra moneda es un pago en divisa.</param>
/// <param name="Rate">Tasa pactada (unidades de la moneda del recibo por una de la línea); <c>null</c> = la registrada.</param>
internal sealed record PaymentLineInput(string Method, decimal Amount, string? Currency, decimal? Rate, string? Reference);

/// <summary>Cuánto de un abono se aplica a un cargo.</summary>
/// <param name="ItemId">Partida de cargo (factura, nota débito).</param>
/// <param name="Amount">En la moneda del cargo; <c>null</c> = la equivalente de <paramref name="CreditAmount"/>.</param>
/// <param name="CreditAmount">En la moneda del abono; <c>null</c> = la equivalente de <paramref name="Amount"/> a la tasa del día.</param>
internal sealed record ApplicationInput(Guid ItemId, decimal? Amount, decimal? CreditAmount);

/// <param name="Currency"><c>null</c> = la de la empresa.</param>
/// <param name="Date"><c>null</c> = hoy en la sucursal.</param>
internal sealed record PaymentInput(
    PaymentKind Kind,
    Guid BranchId,
    Guid PartyId,
    string? Currency,
    DateOnly? Date,
    IReadOnlyList<PaymentLineInput> Lines,
    IReadOnlyList<ApplicationInput> Applications,
    string? Notes);

/// <summary>Conversiones entre monedas con el tipo de tasa de cartera.</summary>
internal sealed class LedgerRates(ICurrencyConverter converter, ICurrenciesApi currencies, IParameters parameters)
{
    /// <summary>Hora con la que se elige la tasa de un día: la última registrada ese día.</summary>
    public static readonly TimeOnly EndOfDay = new(23, 59, 59);

    public Task<Currency?> CurrencyAsync(string code, CancellationToken cancellationToken) => currencies.FindAsync(code, cancellationToken);

    /// <summary>
    /// Convierte <paramref name="amount"/> y devuelve el importe redondeado a <paramref name="decimals"/>, la tasa (destino por una
    /// de origen) y su id.
    /// </summary>
    public async Task<Result<(decimal Amount, decimal Rate, Guid? RateId)>> ConvertAsync(
        decimal amount, string from, string to, DateOnly date, int decimals, CancellationToken cancellationToken)
    {
        if (from == to)
        {
            return Result.Success((amount, 1m, (Guid?)null));
        }

        var type = await parameters.GetAsync(ReceivablesParameters.RateType, ParameterScope.Tenant, cancellationToken);
        var converted = await converter.ConvertAsync(new ConversionRequest(amount, from, to, date, EndOfDay, type), cancellationToken);
        if (converted.IsFailure)
        {
            return Result.Failure<(decimal, decimal, Guid?)>(converted.Error);
        }

        var applied = converted.Value.Rate!;
        var rate = applied.Inverted ? decimal.Round(1m / applied.Rate, 10, MidpointRounding.AwayFromZero) : applied.Rate;
        return Result.Success((decimal.Round(converted.Value.ExactAmount, decimals, MidpointRounding.AwayFromZero), rate, (Guid?)applied.Id));
    }
}

/// <summary>Calcula las aplicaciones de un abono a varios cargos ya bloqueados.</summary>
internal sealed class Allocator(LedgerRates rates)
{
    /// <summary>
    /// Valida y calcula; no escribe. <paramref name="charges"/> son las partidas bloqueadas; <paramref name="credit"/> el abono
    /// con su saldo actual.
    /// </summary>
    public async Task<Result<IReadOnlyList<(ItemRow Charge, ItemRow Credit, AllocationAmounts Amounts)>>> PlanAsync(
        ItemRow credit, IReadOnlyList<ApplicationInput> inputs, IReadOnlyDictionary<Guid, ItemRow> charges, DateOnly date,
        CancellationToken cancellationToken)
    {
        var plan = new List<(ItemRow, ItemRow, AllocationAmounts)>();
        var current = charges.ToDictionary(c => c.Key, c => c.Value);
        foreach (var input in inputs)
        {
            if (!current.TryGetValue(input.ItemId, out var charge) || charge.Cancelled || charge.Side != credit.Side ||
                charge.PartyId != credit.PartyId || charge.CompanyId != credit.CompanyId)
            {
                return Fail(ReceivablesErrors.ItemMismatch.With("item", input.ItemId));
            }

            if (charge.Nature != LedgerNature.Charge)
            {
                return Fail(ReceivablesErrors.NatureMismatch.With("item", input.ItemId));
            }

            if (plan.Count > 0 && credit.Balance <= 0 && input.Amount is null && input.CreditAmount is null)
            {
                // «Todo lo que alcance» y ya no alcanza para esta: las anteriores usaron el abono.
                continue;
            }

            var amounts = await AmountsAsync(charge, credit, input, date, cancellationToken);
            if (amounts.IsFailure)
            {
                return Fail(amounts.Error);
            }

            var (chargeAmount, creditAmount) = amounts.Value;
            if (chargeAmount > charge.Balance)
            {
                return Fail(ReceivablesErrors.ExceedsBalance
                    .With("item", charge.Number ?? charge.Id.ToString()).With("balance", charge.Balance).With("requested", chargeAmount));
            }

            if (creditAmount > credit.Balance)
            {
                return Fail(ReceivablesErrors.ExceedsCredit.With("available", credit.Balance).With("requested", creditAmount));
            }

            var allocated = LedgerMath.Allocate(credit.Side, charge.ToBalance(), credit.ToBalance(), chargeAmount, creditAmount);
            plan.Add((charge, credit, allocated));
            current[charge.Id] = charge.After(allocated.ChargeAmount, allocated.ChargeBase);
            credit = credit.After(allocated.CreditAmount, allocated.CreditBase);
        }

        return Result.Success<IReadOnlyList<(ItemRow, ItemRow, AllocationAmounts)>>(plan);
    }

    private async Task<Result<(decimal Charge, decimal Credit)>> AmountsAsync(
        ItemRow charge, ItemRow credit, ApplicationInput input, DateOnly date, CancellationToken cancellationToken)
    {
        if (input.Amount is <= 0 || input.CreditAmount is <= 0)
        {
            return Result.Failure<(decimal, decimal)>(ReceivablesErrors.AmountRequired);
        }

        if (input.Amount is null && input.CreditAmount is null)
        {
            return await AllThatFitsAsync(charge, credit, date, cancellationToken);
        }

        if (charge.Currency == credit.Currency)
        {
            var same = input.Amount ?? input.CreditAmount!.Value;
            return input.Amount is { } a && input.CreditAmount is { } c && a != c
                ? Result.Failure<(decimal, decimal)>(ReceivablesErrors.AmountRequired)
                : Result.Success((same, same));
        }

        if (input is { Amount: { } both, CreditAmount: { } negotiated })
        {
            return Result.Success((both, negotiated));
        }

        // Pago en otra moneda: lo que falta se convierte con la tasa del día de la aplicación.
        var (from, to, amount) = input.Amount is { } given ? (charge.Currency, credit.Currency, given) : (credit.Currency, charge.Currency, input.CreditAmount!.Value);
        var target = await rates.CurrencyAsync(to, cancellationToken);
        var converted = await rates.ConvertAsync(amount, from, to, date, target?.DecimalPlaces ?? 2, cancellationToken);
        if (converted.IsFailure)
        {
            return Result.Failure<(decimal, decimal)>(converted.Error);
        }

        return Result.Success(input.Amount is not null ? (amount, converted.Value.Amount) : (converted.Value.Amount, amount));
    }

    /// <summary>Sin importe: se cancela del cargo todo lo que alcance el saldo a favor (convertido con la tasa del día).</summary>
    private async Task<Result<(decimal Charge, decimal Credit)>> AllThatFitsAsync(
        ItemRow charge, ItemRow credit, DateOnly date, CancellationToken cancellationToken)
    {
        if (charge.Currency == credit.Currency)
        {
            var same = Math.Min(charge.Balance, credit.Balance);
            return same > 0 ? Result.Success((same, same)) : Result.Failure<(decimal, decimal)>(ReceivablesErrors.AmountRequired);
        }

        var chargeCurrency = await rates.CurrencyAsync(charge.Currency, cancellationToken);
        var creditCurrency = await rates.CurrencyAsync(credit.Currency, cancellationToken);
        var available = await rates.ConvertAsync(credit.Balance, credit.Currency, charge.Currency, date, chargeCurrency?.DecimalPlaces ?? 2, cancellationToken);
        if (available.IsFailure)
        {
            return Result.Failure<(decimal, decimal)>(available.Error);
        }

        if (available.Value.Amount < charge.Balance)
        {
            // El abono no alcanza: se usa entero.
            return available.Value.Amount > 0
                ? Result.Success((available.Value.Amount, credit.Balance))
                : Result.Failure<(decimal, decimal)>(ReceivablesErrors.AmountRequired);
        }

        var needed = await rates.ConvertAsync(charge.Balance, charge.Currency, credit.Currency, date, creditCurrency?.DecimalPlaces ?? 2, cancellationToken);
        return needed.IsFailure
            ? Result.Failure<(decimal, decimal)>(needed.Error)
            : Result.Success((charge.Balance, Math.Min(needed.Value.Amount, credit.Balance)));
    }

    private static Result<IReadOnlyList<(ItemRow, ItemRow, AllocationAmounts)>> Fail(Error error) =>
        Result.Failure<IReadOnlyList<(ItemRow, ItemRow, AllocationAmounts)>>(error);
}

/// <summary>Recibos de caja y comprobantes de egreso: varios medios de pago, en la moneda que sea, aplicados al registrarlos.</summary>
internal sealed class PaymentsService(
    ILedgerWriters writers,
    LedgerRates rates,
    Allocator allocator,
    IOrganizationDirectory organization,
    IPartiesApi parties,
    INumberingService numbering,
    IRuleEvaluator rules,
    ILocalizationExtensions localization,
    IParameters parameters)
{
    public async Task<Result<Guid>> IssueAsync(PaymentInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var branch = await organization.FindBranchAsync(input.BranchId, cancellationToken);
        if (branch is not { IsActive: true })
        {
            return Result.Failure<Guid>(ReceivablesErrors.BranchNotFound);
        }

        var role = input.Kind == PaymentKind.Receipt ? PartyRoles.Customer : PartyRoles.Supplier;
        var party = await parties.FindAsync(input.PartyId, cancellationToken);
        if (party is not { IsActive: true } || !party.Roles.Contains(role) || (party.CompanyId is { } own && own != branch.CompanyId))
        {
            return Result.Failure<Guid>(ReceivablesErrors.PartyInvalid.With("role", role));
        }

        var date = input.Date ?? branch.Today;
        var lines = await LinesAsync(input, branch, date, cancellationToken);
        if (lines.IsFailure)
        {
            return Result.Failure<Guid>(lines.Error);
        }

        var (currency, paymentLines, total, rate, rateId, baseAmount) = lines.Value;
        var taxes = await TaxesAsync(input.Kind, branch, paymentLines, date, cancellationToken);
        if (taxes.IsFailure)
        {
            return Result.Failure<Guid>(taxes.Error);
        }

        var series = await numbering.SelectAsync(new NumberingRequest(ReceivablesNames.DocumentType(input.Kind), input.BranchId), cancellationToken);
        if (series.IsFailure)
        {
            return Result.Failure<Guid>(series.Error);
        }

        var needsSession = input.Kind == PaymentKind.Receipt && paymentLines.Exists(l => l.Method == PaymentMethods.Cash) &&
            await parameters.GetAsync(
                ReceivablesParameters.CashSessionRequired, ParameterScope.Branch(branch.CompanyId, branch.Id), cancellationToken);
        var paymentId = Guid.CreateVersion7();
        var itemId = Guid.CreateVersion7();
        return await writers.InTransactionAsync<Guid>(
            async (ledger, transaction) =>
            {
                // Antes del consecutivo: si el turno se está cerrando, se espera sin frenar a los demás cajeros.
                var session = input.Kind == PaymentKind.Receipt ? await ledger.LockOwnCashSessionAsync(branch.Id) : null;
                if (needsSession && session is null)
                {
                    return Result.Failure<Guid>(ReceivablesErrors.SessionRequired);
                }

                var number = await numbering.NextAsync(series.Value.SeriesId, transaction, cancellationToken);
                if (number.IsFailure)
                {
                    return Result.Failure<Guid>(number.Error);
                }

                var side = ReceivablesNames.SideOf(input.Kind);
                await ledger.InsertItemAsync(new NewItem(
                    itemId, branch.CompanyId, branch.Id, input.PartyId, side, LedgerNature.Credit, ReceivablesNames.DocumentType(input.Kind),
                    paymentId, number.Value.Text, date, date, currency.Code, total, branch.CompanyBaseCurrency, baseAmount, false, null, []));
                await ledger.InsertPaymentAsync(
                    new NewPayment(
                        paymentId, input.Kind, branch.CompanyId, branch.Id, input.PartyId, date, number.Value.SeriesId, number.Value.Number,
                        number.Value.Text, currency.Code, total, branch.CompanyBaseCurrency, rate, rateId, baseAmount, itemId,
                        taxes.Value.RuleSetId, string.IsNullOrWhiteSpace(input.Notes) ? null : input.Notes.Trim(), session),
                    paymentLines,
                    taxes.Value.Taxes);

                if (input.Applications.Count > 0)
                {
                    var locked = await ledger.LockItemsAsync([itemId, .. input.Applications.Select(a => a.ItemId)]);
                    var plan = await allocator.PlanAsync(locked[itemId], input.Applications, locked, date, cancellationToken);
                    if (plan.IsFailure)
                    {
                        return Result.Failure<Guid>(plan.Error);
                    }

                    foreach (var (charge, credit, amounts) in plan.Value)
                    {
                        await ledger.InsertAllocationAsync(charge, credit, amounts, date, paymentId, automatic: false);
                    }
                }

                return Result.Success(paymentId);
            },
            cancellationToken);
    }

    private async Task<Result<(Currency Currency, List<NewPaymentLine> Lines, decimal Total, decimal Rate, Guid? RateId, decimal BaseAmount)>> LinesAsync(
        PaymentInput input, BranchDto branch, DateOnly date, CancellationToken cancellationToken)
    {
        if (input.Lines.Count == 0)
        {
            return Failure(ReceivablesErrors.NoLines);
        }

        var currency = await rates.CurrencyAsync(input.Currency ?? branch.CompanyBaseCurrency, cancellationToken);
        if (currency is null)
        {
            return Failure(ReceivablesErrors.CurrencyUnknown.With("currency", input.Currency));
        }

        var converted = new List<(PaymentLineInput Line, Currency Currency, decimal Amount, decimal Rate, Guid? RateId)>();
        for (var i = 0; i < input.Lines.Count; i++)
        {
            var line = input.Lines[i];
            if (!PaymentMethods.All.Contains(line.Method))
            {
                return Failure(ReceivablesErrors.MethodInvalid.With("line", i + 1).With("method", line.Method));
            }

            var lineCurrency = await rates.CurrencyAsync(line.Currency ?? currency.Code, cancellationToken);
            if (lineCurrency is null)
            {
                return Failure(ReceivablesErrors.CurrencyUnknown.With("currency", line.Currency));
            }

            if (line.Amount <= 0 || decimal.Round(line.Amount, lineCurrency.DecimalPlaces) != line.Amount)
            {
                return Failure(ReceivablesErrors.AmountInvalid.With("line", i + 1));
            }

            if (line.Rate is { } agreed && lineCurrency.Code != currency.Code)
            {
                converted.Add((line, lineCurrency, decimal.Round(line.Amount * agreed, currency.DecimalPlaces, MidpointRounding.AwayFromZero), agreed, null));
                continue;
            }

            var inPayment = await rates.ConvertAsync(line.Amount, lineCurrency.Code, currency.Code, date, currency.DecimalPlaces, cancellationToken);
            if (inPayment.IsFailure)
            {
                return Failure(inPayment.Error);
            }

            converted.Add((line, lineCurrency, inPayment.Value.Amount, inPayment.Value.Rate, inPayment.Value.RateId));
        }

        var total = converted.Sum(c => c.Amount);
        var toBase = await rates.ConvertAsync(total, currency.Code, branch.CompanyBaseCurrency, date, LedgerMath.BaseDecimals, cancellationToken);
        if (toBase.IsFailure)
        {
            return Failure(toBase.Error);
        }

        var baseAmount = toBase.Value.Amount;
        var lines = new List<NewPaymentLine>();
        var assigned = 0m;
        for (var i = 0; i < converted.Count; i++)
        {
            var (line, lineCurrency, amount, rate, rateId) = converted[i];
            var lineBase = i == converted.Count - 1
                ? baseAmount - assigned
                : decimal.Round(baseAmount * amount / total, LedgerMath.BaseDecimals, MidpointRounding.AwayFromZero);
            assigned += lineBase;
            lines.Add(new NewPaymentLine(
                Guid.CreateVersion7(), i + 1, line.Method, lineCurrency.Code, line.Amount, rate, rateId, amount, lineBase,
                string.IsNullOrWhiteSpace(line.Reference) ? null : line.Reference.Trim()));
        }

        return Result.Success((currency, lines, total, toBase.Value.Rate, toBase.Value.RateId, baseAmount));

        static Result<(Currency, List<NewPaymentLine>, decimal, decimal, Guid?, decimal)> Failure(Error error) =>
            Result.Failure<(Currency, List<NewPaymentLine>, decimal, decimal, Guid?, decimal)>(error);
    }

    /// <summary>Impuestos sobre pagos que piden las reglas publicadas (los define el paquete de país); sin conjunto, ninguno.</summary>
    private async Task<Result<(Guid? RuleSetId, List<NewPaymentTax> Taxes)>> TaxesAsync(
        PaymentKind kind, BranchDto branch, IReadOnlyList<NewPaymentLine> lines, DateOnly date, CancellationToken cancellationToken)
    {
        var package = (await localization.FindCompanyAsync(branch.CompanyId, cancellationToken))?.Package;
        var ruleSet = localization.Get<ITaxRuleProvider>(package).Resolve(package, TaxRuleBaseSets.Payments);
        Guid? ruleSetId = null;
        var taxes = new List<NewPaymentTax>();
        foreach (var line in lines)
        {
            var context = RuleContext.Create(PaymentTaxRules.Definition, new Dictionary<string, RuleValue>(StringComparer.Ordinal)
            {
                [PaymentTaxRules.Kind] = RuleValue.From(ReceivablesNames.Write(kind)),
                [PaymentTaxRules.Method] = RuleValue.From(line.Method),
                [PaymentTaxRules.Currency] = RuleValue.From(line.Currency),
                [PaymentTaxRules.ForeignCurrency] = RuleValue.From(line.Currency != branch.CompanyBaseCurrency),
                [PaymentTaxRules.BaseAmount] = RuleValue.From(line.BaseAmount),
                [PaymentTaxRules.BranchCode] = RuleValue.From(branch.Code),
            });
            if (context.IsFailure)
            {
                return Result.Failure<(Guid?, List<NewPaymentTax>)>(context.Error);
            }

            var evaluated = await rules.EvaluateAsync(ruleSet.RuleSetCode, context.Value, date, cancellationToken);
            if (evaluated.IsFailure)
            {
                if (evaluated.Error.Code == RuleEvaluationErrors.NotPublished.Code)
                {
                    return ruleSet.Required
                        ? Result.Failure<(Guid?, List<NewPaymentTax>)>(LocalizationErrors.RulesNotReady.With("ruleSet", ruleSet.RuleSetCode))
                        : Result.Success<(Guid?, List<NewPaymentTax>)>((null, []));
                }

                return Result.Failure<(Guid?, List<NewPaymentTax>)>(evaluated.Error);
            }

            ruleSetId = evaluated.Value.RuleSetId;
            var decimals = (await rates.CurrencyAsync(line.Currency, cancellationToken))?.DecimalPlaces ?? 2;
            foreach (var applied in evaluated.Value.Applied)
            {
                var percent = applied.Outcome[PaymentTaxRules.RatePercent].Number;
                var amount = decimal.Round(line.Amount * percent / 100m, decimals, MidpointRounding.AwayFromZero);
                var baseAmount = decimal.Round(line.BaseAmount * percent / 100m, LedgerMath.BaseDecimals, MidpointRounding.AwayFromZero);
                taxes.Add(new NewPaymentTax(
                    line.Id, applied.Outcome[PaymentTaxRules.TaxCode].Text, applied.Code, percent, line.Amount, amount, baseAmount));
            }
        }

        return Result.Success((ruleSetId, taxes));
    }
}

/// <summary>Aplicar saldos a favor (anticipos, notas crédito, pagos sin aplicar) a facturas, y desaplicar.</summary>
internal sealed class ApplicationsService(ILedgerWriters writers, Allocator allocator, IOrganizationDirectory organization)
{
    /// <summary>Aplica el saldo de una partida de abono a uno o varios cargos del mismo tercero.</summary>
    /// <returns>Las aplicaciones creadas.</returns>
    public Task<Result<IReadOnlyList<Guid>>> ApplyAsync(
        Guid creditItemId, IReadOnlyList<ApplicationInput> inputs, DateOnly? date, CancellationToken cancellationToken) =>
        writers.InTransactionAsync<IReadOnlyList<Guid>>(
            async (ledger, _) =>
            {
                var locked = await ledger.LockItemsAsync([creditItemId, .. inputs.Select(i => i.ItemId)]);
                if (!locked.TryGetValue(creditItemId, out var credit))
                {
                    return Result.Failure<IReadOnlyList<Guid>>(ReceivablesErrors.ItemNotFound);
                }

                if (credit.Nature != LedgerNature.Credit || credit.Cancelled)
                {
                    return Result.Failure<IReadOnlyList<Guid>>(ReceivablesErrors.NatureMismatch.With("item", creditItemId));
                }

                var on = date ?? (await organization.FindBranchAsync(credit.BranchId, cancellationToken))?.Today ?? credit.DocumentDate;
                var plan = await allocator.PlanAsync(credit, inputs, locked, on, cancellationToken);
                if (plan.IsFailure)
                {
                    return Result.Failure<IReadOnlyList<Guid>>(plan.Error);
                }

                var created = new List<Guid>();
                foreach (var (charge, from, amounts) in plan.Value)
                {
                    created.Add(await ledger.InsertAllocationAsync(charge, from, amounts, on, null, automatic: false));
                }

                return Result.Success<IReadOnlyList<Guid>>(created);
            },
            cancellationToken);

    /// <summary>Desaplica: el cargo vuelve a deber y el abono vuelve a quedar a favor. La diferencia en cambio se reversa.</summary>
    public Task<Result<Guid>> ReverseAsync(Guid allocationId, string? reason, DateOnly? date, CancellationToken cancellationToken) =>
        writers.InTransactionAsync<Guid>(
            async (ledger, _) =>
            {
                var found = await ledger.LockAllocationAsync(allocationId);
                if (found is null)
                {
                    return Result.Failure<Guid>(ReceivablesErrors.ApplicationNotFound);
                }

                if (found.Reversed)
                {
                    return Result.Failure<Guid>(ReceivablesErrors.AlreadyReversed);
                }

                if (found.Automatic)
                {
                    return Result.Failure<Guid>(ReceivablesErrors.AutomaticApplication);
                }

                var items = await ledger.LockItemsAsync([found.ChargeItemId, found.CreditItemId]);
                var on = date ?? (await organization.FindBranchAsync(items[found.ChargeItemId].BranchId, cancellationToken))?.Today
                    ?? items[found.ChargeItemId].DocumentDate;
                await ledger.ReverseAllocationAsync(found, on, string.IsNullOrWhiteSpace(reason) ? null : reason.Trim());
                return Result.Success(found.Id);
            },
            cancellationToken);
}
