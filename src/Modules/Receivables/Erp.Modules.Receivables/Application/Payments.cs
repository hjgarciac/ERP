using System.Data.Common;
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

/// <summary>Un recibo o comprobante ya validado y calculado: solo le falta el turno, el número y escribirse.</summary>
internal sealed record PreparedPayment(
    PaymentKind Kind,
    BranchDto Branch,
    Guid PartyId,
    DateOnly Date,
    Currency Currency,
    IReadOnlyList<NewPaymentLine> Lines,
    decimal Total,
    decimal Rate,
    Guid? RateId,
    decimal BaseAmount,
    Guid? TaxRuleSetId,
    IReadOnlyList<NewPaymentTax> Taxes,
    Guid SeriesId,
    bool NeedsSession,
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
    LocalizationRegistry packages,
    IParameters parameters)
{
    /// <summary>Lo que vale hoy en la sucursal un pago en otra moneda, con la misma tasa y el mismo redondeo que al registrarlo.</summary>
    public async Task<Result<(decimal Amount, decimal Rate)>> ConvertAsync(
        Guid branchId, string from, string to, decimal amount, CancellationToken cancellationToken)
    {
        if (await organization.FindBranchAsync(branchId, cancellationToken) is not { IsActive: true } branch)
        {
            return Result.Failure<(decimal, decimal)>(ReceivablesErrors.BranchNotFound);
        }

        var source = await rates.CurrencyAsync(from, cancellationToken);
        var target = await rates.CurrencyAsync(to, cancellationToken);
        if (source is null || target is null)
        {
            return Result.Failure<(decimal, decimal)>(ReceivablesErrors.CurrencyUnknown.With("currency", source is null ? from : to));
        }

        if (!IsValidAmount(amount, source))
        {
            return Result.Failure<(decimal, decimal)>(ReceivablesErrors.AmountInvalid.With("line", 1));
        }

        var converted = await rates.ConvertAsync(amount, source.Code, target.Code, branch.Today, target.DecimalPlaces, cancellationToken);
        return converted.IsSuccess
            ? Result.Success((converted.Value.Amount, converted.Value.Rate))
            : Result.Failure<(decimal, decimal)>(converted.Error);
    }

    private static bool IsValidAmount(decimal amount, Currency currency) =>
        amount > 0 && decimal.Round(amount, currency.DecimalPlaces) == amount;

    /// <summary>Registra el recibo o comprobante en una transacción propia.</summary>
    public async Task<Result<Guid>> IssueAsync(PaymentInput input, CancellationToken cancellationToken)
    {
        var prepared = await PrepareAsync(input, cancellationToken);
        if (prepared.IsFailure)
        {
            return Result.Failure<Guid>(prepared.Error);
        }

        return await writers.InTransactionAsync<Guid>(
            async (ledger, transaction) =>
            {
                var session = await TakeCashSessionAsync(prepared.Value, ledger);
                if (session.IsFailure)
                {
                    return Result.Failure<Guid>(session.Error);
                }

                var receipt = await RegisterAsync(prepared.Value, session.Value, input.Applications, ledger, transaction, cancellationToken);
                return receipt.IsSuccess ? Result.Success(receipt.Value.Id) : Result.Failure<Guid>(receipt.Error);
            },
            cancellationToken);
    }

    /// <summary>Todo lo que se puede comprobar y calcular sin transacción. No mira <see cref="PaymentInput.Applications"/>.</summary>
    public async Task<Result<PreparedPayment>> PrepareAsync(PaymentInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var branch = await organization.FindBranchAsync(input.BranchId, cancellationToken);
        if (branch is not { IsActive: true })
        {
            return Result.Failure<PreparedPayment>(ReceivablesErrors.BranchNotFound);
        }

        var role = input.Kind == PaymentKind.Receipt ? PartyRoles.Customer : PartyRoles.Supplier;
        var party = await parties.FindAsync(input.PartyId, cancellationToken);
        if (party is not { IsActive: true } || !party.Roles.Contains(role) || (party.CompanyId is { } own && own != branch.CompanyId))
        {
            return Result.Failure<PreparedPayment>(ReceivablesErrors.PartyInvalid.With("role", role));
        }

        var date = input.Date ?? branch.Today;
        var lines = await LinesAsync(input, branch, date, cancellationToken);
        if (lines.IsFailure)
        {
            return Result.Failure<PreparedPayment>(lines.Error);
        }

        var (currency, paymentLines, total, rate, rateId, baseAmount) = lines.Value;
        var taxes = await TaxesAsync(input.Kind, branch, paymentLines, date, cancellationToken);
        if (taxes.IsFailure)
        {
            return Result.Failure<PreparedPayment>(taxes.Error);
        }

        var series = await numbering.SelectAsync(new NumberingRequest(ReceivablesNames.DocumentType(input.Kind), input.BranchId), cancellationToken);
        if (series.IsFailure)
        {
            return Result.Failure<PreparedPayment>(series.Error);
        }

        var needsSession = input.Kind == PaymentKind.Receipt && paymentLines.Exists(l => l.Method == PaymentMethods.Cash) &&
            await parameters.GetAsync(
                ReceivablesParameters.CashSessionRequired, ParameterScope.Branch(branch.CompanyId, branch.Id), cancellationToken);
        return Result.Success(new PreparedPayment(
            input.Kind, branch, input.PartyId, date, currency, paymentLines, total, rate, rateId, baseAmount, taxes.Value.RuleSetId,
            taxes.Value.Taxes, series.Value.SeriesId, needsSession, string.IsNullOrWhiteSpace(input.Notes) ? null : input.Notes.Trim()));
    }

    /// <summary>
    /// El turno abierto de quien cobra, que no se puede cerrar hasta el final de la transacción. Va antes de cualquier consecutivo: si
    /// el turno se está cerrando, se espera sin frenar a los demás cajeros.
    /// </summary>
    public static async Task<Result<Guid?>> TakeCashSessionAsync(PreparedPayment payment, ILedgerWriter ledger)
    {
        var session = payment.Kind == PaymentKind.Receipt ? await ledger.LockOwnCashSessionAsync(payment.Branch.Id) : null;
        return payment.NeedsSession && session is null
            ? Result.Failure<Guid?>(ReceivablesErrors.SessionRequired)
            : Result.Success(session);
    }

    /// <summary>Numera y escribe el recibo, y lo aplica a sus cargos, que se bloquean aquí.</summary>
    /// <param name="payment">El recibo preparado.</param>
    /// <param name="session">Lo que devolvió <see cref="TakeCashSessionAsync"/> en esta transacción.</param>
    /// <param name="applications">A qué se aplica; vacío = queda a favor del tercero.</param>
    /// <param name="ledger">La cartera sobre <paramref name="transaction"/>.</param>
    /// <param name="transaction">Transacción abierta, con el tenant ya fijado.</param>
    /// <param name="cancellationToken">Cancelación.</param>
    public async Task<Result<CollectedReceipt>> RegisterAsync(
        PreparedPayment payment, Guid? session, IReadOnlyList<ApplicationInput> applications, ILedgerWriter ledger, DbTransaction transaction,
        CancellationToken cancellationToken)
    {
        var number = await numbering.NextAsync(payment.SeriesId, transaction, cancellationToken);
        if (number.IsFailure)
        {
            return Result.Failure<CollectedReceipt>(number.Error);
        }

        var (branch, date, currency) = (payment.Branch, payment.Date, payment.Currency.Code);
        var paymentId = Guid.CreateVersion7();
        var itemId = Guid.CreateVersion7();
        await ledger.InsertItemAsync(new NewItem(
            itemId, branch.CompanyId, branch.Id, payment.PartyId, ReceivablesNames.SideOf(payment.Kind), LedgerNature.Credit,
            ReceivablesNames.DocumentType(payment.Kind), paymentId, number.Value.Text, date, date, currency, payment.Total,
            branch.CompanyBaseCurrency, payment.BaseAmount, false, null, []));
        await ledger.InsertPaymentAsync(
            new NewPayment(
                paymentId, payment.Kind, branch.CompanyId, branch.Id, payment.PartyId, date, number.Value.SeriesId, number.Value.Number,
                number.Value.Text, currency, payment.Total, branch.CompanyBaseCurrency, payment.Rate, payment.RateId, payment.BaseAmount, itemId,
                payment.TaxRuleSetId, payment.Notes, session),
            payment.Lines,
            payment.Taxes);

        if (applications.Count > 0)
        {
            var locked = await ledger.LockItemsAsync([itemId, .. applications.Select(a => a.ItemId)]);
            var plan = await allocator.PlanAsync(locked[itemId], applications, locked, date, cancellationToken);
            if (plan.IsFailure)
            {
                return Result.Failure<CollectedReceipt>(plan.Error);
            }

            foreach (var (charge, credit, amounts) in plan.Value)
            {
                await ledger.InsertAllocationAsync(charge, credit, amounts, date, paymentId, automatic: false);
            }
        }

        return Result.Success(new CollectedReceipt(paymentId, number.Value.Text));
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

            if (!IsValidAmount(line.Amount, lineCurrency))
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
        var company = await localization.FindCompanyAsync(branch.CompanyId, cancellationToken);
        var package = company?.Package;
        var companyInputs = company is null ? null : packages.CompanyTaxInputs(company, date);
        var ruleSet = localization.Get<ITaxRuleProvider>(package).Resolve(package, TaxRuleBaseSets.Payments);
        Guid? ruleSetId = null;
        var taxes = new List<NewPaymentTax>();
        foreach (var line in lines)
        {
            var values = new Dictionary<string, RuleValue>(StringComparer.Ordinal)
            {
                [PaymentTaxRules.Kind] = RuleValue.From(ReceivablesNames.Write(kind)),
                [PaymentTaxRules.Method] = RuleValue.From(line.Method),
                [PaymentTaxRules.Currency] = RuleValue.From(line.Currency),
                [PaymentTaxRules.ForeignCurrency] = RuleValue.From(line.Currency != branch.CompanyBaseCurrency),
                [PaymentTaxRules.BaseAmount] = RuleValue.From(line.BaseAmount),
                [PaymentTaxRules.BranchCode] = RuleValue.From(branch.Code),
            };
            if (companyInputs?.GetValueOrDefault(PaymentTaxRules.CompanyTaxpayerClass) is { } taxpayerClass)
            {
                values[PaymentTaxRules.CompanyTaxpayerClass] = RuleValue.From(taxpayerClass);
            }

            var context = RuleContext.Create(PaymentTaxRules.Definition, values);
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
