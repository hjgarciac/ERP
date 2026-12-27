using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Pagination;
using Erp.BuildingBlocks.Persistence;
using Erp.Modules.Parties.Contracts;
using Erp.Modules.Receivables.Application;
using Erp.Modules.Receivables.Contracts;
using Erp.Modules.Receivables.Domain;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Receivables.Infrastructure;

/// <summary>Filtro de partidas.</summary>
/// <param name="DocumentIds">Solo las de estos documentos (ventas, compras); vacío, todas.</param>
/// <param name="OpenOnly">Solo las que tienen saldo (y no están anuladas).</param>
internal sealed record ItemFilter(LedgerSide Side, Guid? PartyId, Guid? CompanyId, Guid? BranchId, IReadOnlyList<Guid> DocumentIds, bool OpenOnly);

/// <summary>Una partida con sus vencimientos y aplicaciones.</summary>
internal sealed record ItemView(OpenItem Item, IReadOnlyList<ItemInstallment> Installments, IReadOnlyList<(Allocation Allocation, OpenItem Other)> Allocations);

/// <summary>Un recibo o egreso con sus líneas, impuestos, partida y aplicaciones.</summary>
internal sealed record PaymentView(
    Payment Payment,
    IReadOnlyList<PaymentLine> Lines,
    IReadOnlyList<PaymentTax> Taxes,
    OpenItem Item,
    IReadOnlyList<(Allocation Allocation, OpenItem Charge)> Allocations);

/// <summary>Saldo de un tercero en una moneda.</summary>
/// <param name="Charges">Lo que debe (cargos con saldo).</param>
/// <param name="Credits">Lo que tiene a favor (abonos sin aplicar).</param>
/// <param name="CarriedBase">Valor en libros neto (cargos menos abonos) en la moneda de la empresa.</param>
internal sealed record CurrencyBalance(string Currency, decimal Charges, decimal Credits, decimal CarriedBase)
{
    public decimal Net => Charges - Credits;
}

/// <summary>Antigüedad de un tercero en una moneda.</summary>
internal sealed record AgingRow(Guid PartyId, string Currency, decimal Current, decimal Days1To30, decimal Days31To60, decimal Days61To90, decimal Over90, decimal Credits)
{
    public decimal Total => Current + Days1To30 + Days31To60 + Days61To90 + Over90 - Credits;
}

/// <summary>Lecturas de cartera, siempre dentro de las sucursales donde el usuario tiene el permiso.</summary>
internal sealed class ReceivablesQueries(ReceivablesDbContext db, IAccessControl access)
{
    private static readonly Keyset<OpenItem> ByDue = Keyset.For<OpenItem>().Ascending(i => i.DueDate).Unique(i => i.Id);
    private static readonly Keyset<Payment> NewestPayments = Keyset.For<Payment>().Unique(p => p.Id, descending: true);

    public static string ReadPermission(LedgerSide side) =>
        side == LedgerSide.Payable ? ReceivablesPermissions.PayableRead : ReceivablesPermissions.ReceivableRead;

    public static string ReadPermission(PaymentKind kind) =>
        kind == PaymentKind.Disbursement ? ReceivablesPermissions.DisbursementRead : ReceivablesPermissions.ReceiptRead;

    public async Task<CursorPage<OpenItem>> ListItemsAsync(ItemFilter filter, PageRequest page, CancellationToken cancellationToken)
    {
        var allowed = await access.GetAllowedScopesAsync(ReadPermission(filter.Side), DataScopeKind.Branch, cancellationToken);
        var query = db.Items.AsNoTracking().Where(i => i.Side == filter.Side).WhereInScope(allowed, i => i.BranchId);
        query = filter.PartyId is null ? query : query.Where(i => i.PartyId == filter.PartyId);
        query = filter.CompanyId is null ? query : query.Where(i => i.CompanyId == filter.CompanyId);
        query = filter.BranchId is null ? query : query.Where(i => i.BranchId == filter.BranchId);
        query = filter.DocumentIds.Count == 0 ? query : query.Where(i => filter.DocumentIds.Contains(i.SourceId));
        query = filter.OpenOnly ? query.Where(i => i.CancelledAt == null && i.Applied < i.Amount) : query;
        return await db.ExecuteInTenantTransactionAsync(ct => query.ToCursorPageAsync(ByDue, page, ct), cancellationToken);
    }

    /// <summary>La partida con su detalle; <c>null</c> si no existe o el usuario no la puede ver.</summary>
    public async Task<ItemView?> FindItemAsync(Guid id, CancellationToken cancellationToken)
    {
        var item = await db.ExecuteInTenantTransactionAsync(ct => db.Items.AsNoTracking().FirstOrDefaultAsync(i => i.Id == id, ct), cancellationToken);
        if (item is null || (await access.AuthorizeAsync(ReadPermission(item.Side), ReceivablesAccess.Branch(item.BranchId), cancellationToken)).IsFailure)
        {
            return null;
        }

        return await db.ExecuteInTenantTransactionAsync(
            async ct =>
            {
                var installments = await db.Installments.AsNoTracking().Where(i => i.OpenItemId == id).OrderBy(i => i.Number).ToListAsync(ct);
                var allocations = await AllocationsAsync(id, ct);
                return new ItemView(item, installments, allocations);
            },
            cancellationToken);
    }

    public async Task<OpenItem?> FindItemRawAsync(Guid id, CancellationToken cancellationToken) =>
        await db.ExecuteInTenantTransactionAsync(ct => db.Items.AsNoTracking().FirstOrDefaultAsync(i => i.Id == id, ct), cancellationToken);

    public async Task<Allocation?> FindAllocationAsync(Guid id, CancellationToken cancellationToken) =>
        await db.ExecuteInTenantTransactionAsync(ct => db.Allocations.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id, ct), cancellationToken);

    /// <summary>Saldos del tercero por moneda.</summary>
    public async Task<IReadOnlyList<CurrencyBalance>> BalancesAsync(Guid partyId, LedgerSide side, CancellationToken cancellationToken)
    {
        var allowed = await access.GetAllowedScopesAsync(ReadPermission(side), DataScopeKind.Branch, cancellationToken);
        var items = await db.ExecuteInTenantTransactionAsync(
            ct => db.Items.AsNoTracking()
                .Where(i => i.PartyId == partyId && i.Side == side && i.CancelledAt == null && i.Applied < i.Amount)
                .WhereInScope(allowed, i => i.BranchId)
                .Select(i => new { i.Currency, i.Nature, Balance = i.Amount - i.Applied, Carried = i.BaseAmount - i.BaseApplied })
                .ToListAsync(ct),
            cancellationToken);
        return
        [
            .. items.GroupBy(i => i.Currency, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => new CurrencyBalance(
                g.Key,
                g.Where(i => i.Nature == LedgerNature.Charge).Sum(i => i.Balance),
                g.Where(i => i.Nature == LedgerNature.Credit).Sum(i => i.Balance),
                g.Sum(i => i.Nature == LedgerNature.Charge ? i.Carried : -i.Carried))),
        ];
    }

    /// <summary>Antigüedad de la cartera a una fecha por tercero y moneda (lo aplicado cubre primero lo más antiguo).</summary>
    public async Task<IReadOnlyList<AgingRow>> AgingAsync(LedgerSide side, Guid? companyId, Guid? partyId, DateOnly asOf, CancellationToken cancellationToken)
    {
        var allowed = await access.GetAllowedScopesAsync(ReadPermission(side), DataScopeKind.Branch, cancellationToken);
        var query = db.Items.AsNoTracking()
            .Where(i => i.Side == side && i.CancelledAt == null && i.Applied < i.Amount && i.DocumentDate <= asOf)
            .WhereInScope(allowed, i => i.BranchId);
        query = companyId is null ? query : query.Where(i => i.CompanyId == companyId);
        query = partyId is null ? query : query.Where(i => i.PartyId == partyId);
        var (items, installments) = await db.ExecuteInTenantTransactionAsync(
            async ct =>
            {
                var found = await query.ToListAsync(ct);
                var ids = found.Where(i => i.Nature == LedgerNature.Charge).Select(i => i.Id).ToList();
                var dues = await db.Installments.AsNoTracking().Where(i => ids.Contains(i.OpenItemId)).ToListAsync(ct);
                return (found, dues.ToLookup(d => d.OpenItemId));
            },
            cancellationToken);

        var rows = new Dictionary<(Guid, string), decimal[]>();
        foreach (var item in items)
        {
            var buckets = Buckets(rows, item.PartyId, item.Currency);
            if (item.Nature == LedgerNature.Credit)
            {
                buckets[5] += item.Balance;
                continue;
            }

            var schedule = installments[item.Id].Select(i => (i.DueDate, i.Amount)).DefaultIfEmpty((item.DueDate, item.Amount));
            foreach (var (due, pending) in Aging.Pending(schedule, item.Applied))
            {
                buckets[(int)Aging.BucketOf(due, asOf)] += pending;
            }
        }

        return
        [
            .. rows.OrderBy(r => r.Key.Item1).ThenBy(r => r.Key.Item2, StringComparer.Ordinal)
                .Select(r => new AgingRow(r.Key.Item1, r.Key.Item2, r.Value[0], r.Value[1], r.Value[2], r.Value[3], r.Value[4], r.Value[5])),
        ];

        static decimal[] Buckets(Dictionary<(Guid, string), decimal[]> rows, Guid party, string currency)
        {
            if (!rows.TryGetValue((party, currency), out var found))
            {
                found = new decimal[6];
                rows[(party, currency)] = found;
            }

            return found;
        }
    }

    public async Task<CursorPage<Payment>> ListPaymentsAsync(
        PaymentKind kind, Guid? partyId, Guid? branchId, Guid? cashSessionId, DateOnly? from, DateOnly? to, PageRequest page,
        CancellationToken cancellationToken)
    {
        var allowed = await access.GetAllowedScopesAsync(ReadPermission(kind), DataScopeKind.Branch, cancellationToken);
        var query = db.Payments.AsNoTracking().Where(p => p.Kind == kind).WhereInScope(allowed, p => p.BranchId);
        query = partyId is null ? query : query.Where(p => p.PartyId == partyId);
        query = branchId is null ? query : query.Where(p => p.BranchId == branchId);
        query = cashSessionId is null ? query : query.Where(p => p.CashSessionId == cashSessionId);
        query = from is null ? query : query.Where(p => p.PaymentDate >= from);
        query = to is null ? query : query.Where(p => p.PaymentDate <= to);
        return await db.ExecuteInTenantTransactionAsync(ct => query.ToCursorPageAsync(NewestPayments, page, ct), cancellationToken);
    }

    /// <summary>El recibo con su detalle; <c>null</c> si no existe, es de otra clase o el usuario no lo puede ver.</summary>
    public async Task<PaymentView?> FindPaymentAsync(PaymentKind kind, Guid id, CancellationToken cancellationToken)
    {
        var payment = await db.ExecuteInTenantTransactionAsync(
            ct => db.Payments.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id && p.Kind == kind, ct), cancellationToken);
        if (payment is null || (await access.AuthorizeAsync(ReadPermission(kind), ReceivablesAccess.Branch(payment.BranchId), cancellationToken)).IsFailure)
        {
            return null;
        }

        return await db.ExecuteInTenantTransactionAsync(
            async ct => new PaymentView(
                payment,
                await db.PaymentLines.AsNoTracking().Where(l => l.PaymentId == id).OrderBy(l => l.LineNumber).ToListAsync(ct),
                await db.PaymentTaxes.AsNoTracking().Where(t => t.PaymentId == id).OrderBy(t => t.Id).ToListAsync(ct),
                await db.Items.AsNoTracking().SingleAsync(i => i.Id == payment.OpenItemId, ct),
                await AllocationsAsync(payment.OpenItemId, ct)),
            cancellationToken);
    }

    public async Task<(Revaluation Revaluation, IReadOnlyList<RevaluationLine> Lines)?> FindRevaluationAsync(Guid id, CancellationToken cancellationToken) =>
        await db.ExecuteInTenantTransactionAsync<(Revaluation, IReadOnlyList<RevaluationLine>)?>(
            async ct => await db.Revaluations.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, ct) is { } found
                ? (found, await db.RevaluationLines.AsNoTracking().Where(l => l.RevaluationId == id).OrderBy(l => l.Id).ToListAsync(ct))
                : null,
            cancellationToken);

    private async Task<IReadOnlyList<(Allocation, OpenItem)>> AllocationsAsync(Guid itemId, CancellationToken cancellationToken)
    {
        var allocations = await db.Allocations.AsNoTracking()
            .Where(a => a.ChargeItemId == itemId || a.CreditItemId == itemId).OrderBy(a => a.Id).ToListAsync(cancellationToken);
        var others = allocations.Select(a => a.ChargeItemId == itemId ? a.CreditItemId : a.ChargeItemId).Distinct().ToList();
        var items = await db.Items.AsNoTracking().Where(i => others.Contains(i.Id)).ToDictionaryAsync(i => i.Id, cancellationToken);
        return [.. allocations.Select(a => (a, items[a.ChargeItemId == itemId ? a.CreditItemId : a.ChargeItemId]))];
    }
}

/// <summary>
/// Lo que el cliente tiene usado de su cupo (Terceros, ventas): lo que debe menos lo que tiene a favor, en todas sus monedas,
/// expresado en la moneda del límite con la tasa de hoy. Reemplaza al provisional de Terceros.
/// </summary>
internal sealed class ReceivablesCreditUsage(ReceivablesDbContext db, LedgerRates rates, TimeProvider clock) : IPartyCreditUsage
{
    public async Task<decimal> GetUsedAsync(Guid partyId, string currency, CancellationToken cancellationToken)
    {
        var balances = await db.ExecuteInTenantTransactionAsync(
            ct => db.Items.AsNoTracking()
                .Where(i => i.PartyId == partyId && i.Side == LedgerSide.Receivable && i.CancelledAt == null && i.Applied < i.Amount)
                .GroupBy(i => i.Currency)
                .Select(g => new
                {
                    Currency = g.Key,
                    Net = g.Sum(i => i.Nature == LedgerNature.Charge ? i.Amount - i.Applied : i.Applied - i.Amount),
                })
                .ToListAsync(ct),
            cancellationToken);
        var target = await rates.CurrencyAsync(currency, cancellationToken);
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var used = 0m;
        foreach (var balance in balances.Where(b => b.Net != 0))
        {
            var converted = await rates.ConvertAsync(balance.Net, balance.Currency, currency, today, target?.DecimalPlaces ?? 2, cancellationToken);

            // Sin tasa para convertir no se puede decir cuánto usa: se cuenta tal cual antes que ignorarlo.
            used += converted.IsSuccess ? converted.Value.Amount : balance.Net;
        }

        return used;
    }
}

/// <summary>Pagos aplicados a un documento por cobrar, para que ventas no anule una factura con pagos.</summary>
internal sealed class ReceivablesInvoicePayments(ReceivablesDbContext db) : IInvoicePaymentsApi
{
    private static readonly string[] PaymentTypes = [ReceivablesNames.Receipt, ReceivablesNames.Disbursement];

    public async Task<AppliedPayments> GetAppliedAsync(Guid documentId, CancellationToken cancellationToken)
    {
        var applied = await db.ExecuteInTenantTransactionAsync(
            ct => (from item in db.Items.AsNoTracking().Where(i => i.SourceId == documentId)
                   join allocation in db.Allocations.AsNoTracking().Where(a => a.ReversedAt == null) on item.Id equals allocation.ChargeItemId
                   join credit in db.Items.AsNoTracking() on allocation.CreditItemId equals credit.Id
                   where PaymentTypes.Contains(credit.SourceType)
                   select new { item.Currency, allocation.ChargeAmount, credit.SourceId }).ToListAsync(ct),
            cancellationToken);
        return applied.Count == 0
            ? AppliedPayments.None
            : new AppliedPayments(applied.Sum(a => a.ChargeAmount), applied[0].Currency, [.. applied.Select(a => a.SourceId).Distinct()]);
    }
}
