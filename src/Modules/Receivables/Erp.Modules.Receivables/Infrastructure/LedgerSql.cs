using System.Data.Common;
using Dapper;
using Erp.Modules.Receivables.Application;
using Erp.Modules.Receivables.Contracts;
using Erp.Modules.Receivables.Domain;

namespace Erp.Modules.Receivables.Infrastructure;

/// <summary>
/// SQL de la cartera sobre una transacción abierta con el tenant fijado (la de la emisión de un documento o la de un recibo).
/// Las partidas que se van a tocar se bloquean primero (<see cref="LockItemsAsync"/>), en orden de id para no cruzarse con
/// otra transacción.
/// </summary>
internal sealed class LedgerSql(DbTransaction transaction, Guid tenantId, Guid userId, DateTimeOffset now, CancellationToken cancellationToken)
    : ILedgerWriter
{
    private const string ItemColumns =
        """
        id, company_id, branch_id, party_id, side, nature, source_type, source_id, number, document_date, currency, amount, applied,
        base_currency, base_amount, base_applied, cancelled_at IS NOT NULL, document_currency
        """;

    private readonly DbConnection _connection = transaction.Connection
        ?? throw new InvalidOperationException("La transacción ya terminó: la cartera se escribe dentro de ella.");

    public DateTimeOffset Now => now;

    public Guid UserId => userId;

    /// <summary>Bloquea y lee las partidas; las que no existen no vienen.</summary>
    public async Task<Dictionary<Guid, ItemRow>> LockItemsAsync(IEnumerable<Guid> ids)
    {
        var wanted = ids.Distinct().Order().ToArray();
        var rows = await ReadItemsAsync(
            $"SELECT {ItemColumns} FROM receivables.open_item WHERE tenant_id = @Tenant AND id = ANY(@Ids) ORDER BY id FOR UPDATE",
            new { Tenant = tenantId, Ids = wanted });
        return rows.ToDictionary(r => r.Id);
    }

    /// <summary>La partida de un documento, bloqueada; <c>null</c> si no tiene.</summary>
    public async Task<ItemRow?> LockBySourceAsync(Guid sourceId) =>
        (await ReadItemsAsync(
            $"SELECT {ItemColumns} FROM receivables.open_item WHERE tenant_id = @Tenant AND source_id = @Source FOR UPDATE",
            new { Tenant = tenantId, Source = sourceId })).SingleOrDefault();

    public async Task InsertItemAsync(NewItem item)
    {
        await ExecuteAsync(
            """
            INSERT INTO receivables.open_item
                (tenant_id, id, company_id, branch_id, party_id, side, nature, source_type, source_id, number, document_date, due_date,
                 currency, amount, applied, base_currency, base_amount, base_applied, indexed, document_currency, created_at, created_by)
            VALUES (@Tenant, @Id, @CompanyId, @BranchId, @PartyId, @Side, @Nature, @SourceType, @SourceId, @Number, @DocumentDate, @DueDate,
                    @Currency, @Amount, 0, @BaseCurrency, @BaseAmount, 0, @Indexed, @DocumentCurrency, @Now, @User)
            """,
            new
            {
                Tenant = tenantId, item.Id, item.CompanyId, item.BranchId, item.PartyId, Side = (short)item.Side, Nature = (short)item.Nature,
                item.SourceType, item.SourceId, item.Number, item.DocumentDate, item.DueDate, item.Currency, item.Amount, item.BaseCurrency,
                item.BaseAmount, item.Indexed, item.DocumentCurrency, Now = now, User = userId,
            });
        if (item.Installments.Count > 0)
        {
            await ExecuteAsync(
                """
                INSERT INTO receivables.item_installment (tenant_id, id, open_item_id, number, due_date, amount, created_at, created_by)
                SELECT @Tenant, i.id, @Item, i.number, i.due_date, i.amount, @Now, @User
                  FROM unnest(@Ids, @Numbers, @Dates, @Amounts) AS i(id, number, due_date, amount)
                """,
                new
                {
                    Tenant = tenantId, Item = item.Id, Now = now, User = userId,
                    Ids = item.Installments.Select(_ => Guid.CreateVersion7()).ToArray(),
                    Numbers = item.Installments.Select(i => i.Number).ToArray(),
                    Dates = item.Installments.Select(i => i.DueDate).ToArray(),
                    Amounts = item.Installments.Select(i => i.Amount).ToArray(),
                });
        }
    }

    /// <summary>Registra la aplicación y descuenta de ambas partidas (que deben estar bloqueadas).</summary>
    public async Task<Guid> InsertAllocationAsync(
        ItemRow charge, ItemRow credit, AllocationAmounts amounts, DateOnly appliedOn, Guid? paymentId, bool automatic)
    {
        var id = Guid.CreateVersion7();
        await ExecuteAsync(
            """
            INSERT INTO receivables.allocation
                (tenant_id, id, company_id, side, party_id, charge_item_id, credit_item_id, payment_id, applied_on, charge_amount, credit_amount,
                 charge_base, credit_base, fx_difference, automatic, created_at, created_by)
            VALUES (@Tenant, @Id, @CompanyId, @Side, @PartyId, @Charge, @Credit, @PaymentId, @AppliedOn, @ChargeAmount, @CreditAmount,
                    @ChargeBase, @CreditBase, @Difference, @Automatic, @Now, @User);
            UPDATE receivables.open_item SET applied = applied + @ChargeAmount, base_applied = base_applied + @ChargeBase,
                   updated_at = @Now, updated_by = @User
             WHERE tenant_id = @Tenant AND id = @Charge;
            UPDATE receivables.open_item SET applied = applied + @CreditAmount, base_applied = base_applied + @CreditBase,
                   updated_at = @Now, updated_by = @User
             WHERE tenant_id = @Tenant AND id = @Credit;
            """,
            new
            {
                Tenant = tenantId, Id = id, charge.CompanyId, Side = (short)charge.Side, charge.PartyId, Charge = charge.Id, Credit = credit.Id,
                PaymentId = paymentId, AppliedOn = appliedOn, amounts.ChargeAmount, amounts.CreditAmount, amounts.ChargeBase, amounts.CreditBase,
                amounts.Difference, Automatic = automatic, Now = now, User = userId,
            });
        return id;
    }

    /// <summary>Aplicaciones de una partida (como cargo o como abono); con <paramref name="forUpdate"/>, bloqueadas.</summary>
    public Task<List<AllocationRow>> AllocationsOfAsync(Guid itemId, bool activeOnly) =>
        ReadAllocationsAsync(
            $"""
            SELECT id, charge_item_id, credit_item_id, payment_id, charge_amount, credit_amount, charge_base, credit_base, automatic,
                   reversed_at IS NOT NULL
              FROM receivables.allocation
             WHERE tenant_id = @Tenant AND (charge_item_id = @Item OR credit_item_id = @Item)
                   {(activeOnly ? "AND reversed_at IS NULL" : string.Empty)}
             ORDER BY id FOR UPDATE
            """,
            new { Tenant = tenantId, Item = itemId });

    public async Task<IReadOnlyList<Guid>> AllocationItemsAsync(Guid itemId) =>
        [
            .. await _connection.QueryAsync<Guid>(Command(
                "SELECT DISTINCT charge_item_id FROM receivables.allocation WHERE tenant_id = @Tenant AND credit_item_id = @Item",
                new { Tenant = tenantId, Item = itemId })),
        ];

    public async Task<AllocationRow?> LockAllocationAsync(Guid id) =>
        (await ReadAllocationsAsync(
            """
            SELECT id, charge_item_id, credit_item_id, payment_id, charge_amount, credit_amount, charge_base, credit_base, automatic,
                   reversed_at IS NOT NULL
              FROM receivables.allocation WHERE tenant_id = @Tenant AND id = @Id FOR UPDATE
            """,
            new { Tenant = tenantId, Id = id })).SingleOrDefault();

    /// <summary>Desaplica: marca la aplicación y devuelve los importes a ambas partidas (que deben estar bloqueadas).</summary>
    public Task ReverseAllocationAsync(AllocationRow allocation, DateOnly reversedOn, string? reason) =>
        ExecuteAsync(
            """
            UPDATE receivables.allocation SET reversed_on = @ReversedOn, reversed_at = @Now, reversed_by = @User, reversal_reason = @Reason,
                   updated_at = @Now, updated_by = @User
             WHERE tenant_id = @Tenant AND id = @Id AND reversed_at IS NULL;
            UPDATE receivables.open_item SET applied = applied - @ChargeAmount, base_applied = base_applied - @ChargeBase,
                   updated_at = @Now, updated_by = @User
             WHERE tenant_id = @Tenant AND id = @Charge;
            UPDATE receivables.open_item SET applied = applied - @CreditAmount, base_applied = base_applied - @CreditBase,
                   updated_at = @Now, updated_by = @User
             WHERE tenant_id = @Tenant AND id = @Credit;
            """,
            new
            {
                Tenant = tenantId, allocation.Id, ReversedOn = reversedOn, Now = now, User = userId, Reason = reason,
                allocation.ChargeAmount, allocation.ChargeBase, Charge = allocation.ChargeItemId,
                allocation.CreditAmount, allocation.CreditBase, Credit = allocation.CreditItemId,
            });

    public Task CancelItemAsync(Guid itemId) =>
        ExecuteAsync(
            "UPDATE receivables.open_item SET cancelled_at = @Now, updated_at = @Now, updated_by = @User WHERE tenant_id = @Tenant AND id = @Id",
            new { Tenant = tenantId, Id = itemId, Now = now, User = userId });

    /// <summary>
    /// FOR SHARE: varios recibos del mismo turno no se estorban, pero cerrarlo los espera. Si el cierre iba primero, al soltar la fila
    /// PostgreSQL vuelve a mirar la condición y ya no la devuelve.
    /// </summary>
    public Task<Guid?> LockOwnCashSessionAsync(Guid branchId) => _connection.QuerySingleOrDefaultAsync<Guid?>(new CommandDefinition(
        """
        SELECT id FROM receivables.cash_session
         WHERE tenant_id = @Tenant AND cashier_id = @User AND branch_id = @Branch AND closed_at IS NULL
           FOR SHARE
        """,
        new { Tenant = tenantId, User = userId, Branch = branchId },
        transaction,
        cancellationToken: cancellationToken));

    public async Task InsertPaymentAsync(NewPayment payment, IReadOnlyList<NewPaymentLine> lines, IReadOnlyList<NewPaymentTax> taxes)
    {
        await ExecuteAsync(
            """
            INSERT INTO receivables.payment
                (tenant_id, id, kind, company_id, branch_id, party_id, payment_date, series_id, number, number_text, currency, amount,
                 base_currency, rate, rate_id, base_amount, open_item_id, tax_rule_set_id, notes, cash_session_id,
                 created_at, created_by)
            VALUES (@Tenant, @Id, @Kind, @CompanyId, @BranchId, @PartyId, @PaymentDate, @SeriesId, @Number, @NumberText, @Currency, @Amount,
                    @BaseCurrency, @Rate, @RateId, @BaseAmount, @OpenItemId, @TaxRuleSetId, @Notes, @CashSessionId,
                    @Now, @User)
            """,
            new
            {
                Tenant = tenantId, payment.Id, Kind = (short)payment.Kind, payment.CompanyId, payment.BranchId, payment.PartyId,
                payment.PaymentDate, payment.SeriesId, payment.Number, payment.NumberText, payment.Currency, payment.Amount,
                payment.BaseCurrency, payment.Rate, payment.RateId, payment.BaseAmount, payment.OpenItemId, payment.TaxRuleSetId,
                payment.Notes, payment.CashSessionId, Now = now, User = userId,
            });
        await ExecuteAsync(
            """
            INSERT INTO receivables.payment_line
                (tenant_id, id, payment_id, line_number, method, currency, amount, rate, rate_id, payment_amount, base_amount, reference,
                 created_at, created_by)
            SELECT @Tenant, l.id, @Payment, l.line_number, l.method, l.currency, l.amount, l.rate, l.rate_id, l.payment_amount,
                   l.base_amount, l.reference, @Now, @User
              FROM unnest(@Ids, @Numbers, @Methods, @Currencies, @Amounts, @Rates, @RateIds, @PaymentAmounts, @BaseAmounts, @References)
                   AS l(id, line_number, method, currency, amount, rate, rate_id, payment_amount, base_amount, reference)
            """,
            new
            {
                Tenant = tenantId, Payment = payment.Id, Now = now, User = userId,
                Ids = lines.Select(l => l.Id).ToArray(), Numbers = lines.Select(l => l.LineNumber).ToArray(),
                Methods = lines.Select(l => l.Method).ToArray(), Currencies = lines.Select(l => l.Currency).ToArray(),
                Amounts = lines.Select(l => l.Amount).ToArray(), Rates = lines.Select(l => l.Rate).ToArray(),
                RateIds = lines.Select(l => l.RateId).ToArray(), PaymentAmounts = lines.Select(l => l.PaymentAmount).ToArray(),
                BaseAmounts = lines.Select(l => l.BaseAmount).ToArray(), References = lines.Select(l => l.Reference).ToArray(),
            });
        if (taxes.Count > 0)
        {
            await ExecuteAsync(
                """
                INSERT INTO receivables.payment_tax
                    (tenant_id, id, payment_id, line_id, tax_code, rule_code, rate, tax_base, amount, base_amount, created_at, created_by)
                SELECT @Tenant, t.id, @Payment, t.line_id, t.tax_code, t.rule_code, t.rate, t.tax_base, t.amount, t.base_amount, @Now, @User
                  FROM unnest(@Ids, @Lines, @Codes, @Rules, @Rates, @Bases, @Amounts, @BaseAmounts)
                       AS t(id, line_id, tax_code, rule_code, rate, tax_base, amount, base_amount)
                """,
                new
                {
                    Tenant = tenantId, Payment = payment.Id, Now = now, User = userId,
                    Ids = taxes.Select(_ => Guid.CreateVersion7()).ToArray(), Lines = taxes.Select(t => t.LineId).ToArray(),
                    Codes = taxes.Select(t => t.TaxCode).ToArray(), Rules = taxes.Select(t => t.RuleCode).ToArray(),
                    Rates = taxes.Select(t => t.Rate).ToArray(), Bases = taxes.Select(t => t.TaxBase).ToArray(),
                    Amounts = taxes.Select(t => t.Amount).ToArray(), BaseAmounts = taxes.Select(t => t.BaseAmount).ToArray(),
                });
        }
    }

    /// <summary>Partidas abiertas en otra moneda que la de la empresa, bloqueadas (nadie las aplica mientras se revalúan).</summary>
    public Task<List<ItemRow>> LockForeignOpenItemsAsync(Guid companyId, DateOnly asOf) =>
        ReadItemsAsync(
            $"""
            SELECT {ItemColumns} FROM receivables.open_item AS i
             WHERE i.tenant_id = @Tenant AND i.company_id = @Company AND i.cancelled_at IS NULL
               AND i.currency <> i.base_currency AND i.document_date <= @AsOf
               AND (i.applied < i.amount
                    OR EXISTS (SELECT 1 FROM receivables.allocation AS a
                                WHERE a.tenant_id = i.tenant_id AND (a.charge_item_id = i.id OR a.credit_item_id = i.id)
                                  AND (a.applied_on > @AsOf OR a.reversed_on > @AsOf)))
             ORDER BY i.id FOR UPDATE OF i
            """,
            new { Tenant = tenantId, Company = companyId, AsOf = asOf });

    /// <summary>
    /// Saldo de cada partida a una fecha: el importe menos lo aplicado (y no desaplicado) hasta ese día. Lo aplicado después de la
    /// fecha de cierre no cuenta.
    /// </summary>
    public async Task<Dictionary<Guid, (decimal Applied, decimal BaseApplied)>> AppliedAsOfAsync(IReadOnlyCollection<Guid> itemIds, DateOnly asOf)
    {
        var rows = await _connection.QueryAsync<(Guid Id, decimal Applied, decimal BaseApplied)>(Command(
            """
            SELECT x.item_id, sum(x.amount), sum(x.base)
              FROM (SELECT a.charge_item_id AS item_id, a.charge_amount AS amount, a.charge_base AS base, a.applied_on, a.reversed_on
                      FROM receivables.allocation a WHERE a.tenant_id = @Tenant AND a.charge_item_id = ANY(@Ids)
                    UNION ALL
                    SELECT a.credit_item_id, a.credit_amount, a.credit_base, a.applied_on, a.reversed_on
                      FROM receivables.allocation a WHERE a.tenant_id = @Tenant AND a.credit_item_id = ANY(@Ids)) x
             WHERE x.applied_on <= @AsOf AND (x.reversed_on IS NULL OR x.reversed_on > @AsOf)
             GROUP BY x.item_id
            """,
            new { Tenant = tenantId, Ids = itemIds.ToArray(), AsOf = asOf }));
        return rows.ToDictionary(r => r.Id, r => (r.Applied, r.BaseApplied));
    }

    public async Task<bool> RevaluationExistsAsync(Guid companyId, DateOnly asOf) =>
        await _connection.ExecuteScalarAsync<bool>(Command(
            "SELECT EXISTS (SELECT 1 FROM receivables.revaluation WHERE tenant_id = @Tenant AND company_id = @Company AND posting_date = @AsOf AND NOT is_reversal)",
            new { Tenant = tenantId, Company = companyId, AsOf = asOf }));

    /// <summary>Candado de las revaluaciones de una empresa (dos a la vez no se pisan).</summary>
    public Task LockCompanyAsync(Guid companyId) =>
        ExecuteAsync(
            "SELECT pg_advisory_xact_lock(hashtextextended('receivables:' || @Tenant || ':revaluation:' || @Company, 0))",
            new { Tenant = tenantId.ToString(), Company = companyId.ToString() });

    public async Task InsertRevaluationAsync(
        Guid id, Guid companyId, bool isReversal, DateOnly postingDate, Guid? reversesId, string baseCurrency, IReadOnlyList<NewRevaluationLine> lines)
    {
        await ExecuteAsync(
            """
            INSERT INTO receivables.revaluation (tenant_id, id, company_id, is_reversal, posting_date, reverses_id, base_currency, difference, created_at, created_by)
            VALUES (@Tenant, @Id, @Company, @IsReversal, @PostingDate, @ReversesId, @BaseCurrency, @Difference, @Now, @User)
            """,
            new
            {
                Tenant = tenantId, Id = id, Company = companyId, IsReversal = isReversal, PostingDate = postingDate, ReversesId = reversesId,
                BaseCurrency = baseCurrency, Difference = lines.Sum(l => l.Difference), Now = now, User = userId,
            });
        if (lines.Count == 0)
        {
            return;
        }

        await ExecuteAsync(
            """
            INSERT INTO receivables.revaluation_line
                (tenant_id, id, revaluation_id, open_item_id, party_id, side, nature, currency, balance, rate, rate_id, carried_base,
                 revalued_base, difference, created_at, created_by)
            SELECT @Tenant, l.id, @Revaluation, l.item, l.party, l.side, l.nature, l.currency, l.balance, l.rate, l.rate_id, l.carried,
                   l.revalued, l.difference, @Now, @User
              FROM unnest(@Ids, @Items, @Parties, @Sides, @Natures, @Currencies, @Balances, @Rates, @RateIds, @Carried, @Revalued, @Differences)
                   AS l(id, item, party, side, nature, currency, balance, rate, rate_id, carried, revalued, difference)
            """,
            new
            {
                Tenant = tenantId, Revaluation = id, Now = now, User = userId,
                Ids = lines.Select(_ => Guid.CreateVersion7()).ToArray(), Items = lines.Select(l => l.OpenItemId).ToArray(),
                Parties = lines.Select(l => l.PartyId).ToArray(), Sides = lines.Select(l => (short)l.Side).ToArray(),
                Natures = lines.Select(l => (short)l.Nature).ToArray(), Currencies = lines.Select(l => l.Currency).ToArray(),
                Balances = lines.Select(l => l.Balance).ToArray(), Rates = lines.Select(l => l.Rate).ToArray(),
                RateIds = lines.Select(l => l.RateId).ToArray(), Carried = lines.Select(l => l.CarriedBase).ToArray(),
                Revalued = lines.Select(l => l.RevaluedBase).ToArray(), Differences = lines.Select(l => l.Difference).ToArray(),
            });
    }

    private async Task<List<ItemRow>> ReadItemsAsync(string sql, object parameters)
    {
        var rows = new List<ItemRow>();
        await using var reader = await _connection.ExecuteReaderAsync(Command(sql, parameters));
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(new ItemRow(
                reader.GetGuid(0), reader.GetGuid(1), reader.GetGuid(2), reader.GetGuid(3), (LedgerSide)reader.GetInt16(4),
                (LedgerNature)reader.GetInt16(5), reader.GetString(6), reader.GetGuid(7), reader.IsDBNull(8) ? null : reader.GetString(8),
                reader.GetFieldValue<DateOnly>(9), reader.GetString(10), reader.GetDecimal(11), reader.GetDecimal(12), reader.GetString(13),
                reader.GetDecimal(14), reader.GetDecimal(15), reader.GetBoolean(16),
                reader.IsDBNull(17) ? null : reader.GetString(17)));
        }

        return rows;
    }

    private async Task<List<AllocationRow>> ReadAllocationsAsync(string sql, object parameters)
    {
        var rows = new List<AllocationRow>();
        await using var reader = await _connection.ExecuteReaderAsync(Command(sql, parameters));
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(new AllocationRow(
                reader.GetGuid(0), reader.GetGuid(1), reader.GetGuid(2), reader.IsDBNull(3) ? null : reader.GetGuid(3), reader.GetDecimal(4),
                reader.GetDecimal(5), reader.GetDecimal(6), reader.GetDecimal(7), reader.GetBoolean(8), reader.GetBoolean(9)));
        }

        return rows;
    }

    private Task<int> ExecuteAsync(string sql, object parameters) => _connection.ExecuteAsync(Command(sql, parameters));

    private CommandDefinition Command(string sql, object parameters) => new(sql, parameters, transaction, cancellationToken: cancellationToken);
}
