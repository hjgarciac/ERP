using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Pagination;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Receivables.Application;
using Erp.Modules.Receivables.Domain;
using Erp.SharedKernel.Results;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Erp.Modules.Receivables.Infrastructure;

internal sealed class CashStore(ReceivablesDbContext db, ITenantContext tenant) : ICashStore
{
    public const string RegisterCodeIndex = "ix_cash_register_code";
    public const string OpenByRegisterIndex = "ix_cash_session_open_register";
    public const string OpenByCashierIndex = "ix_cash_session_open_cashier";

    public Task<CashRegister?> FindRegisterAsync(Guid id, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(ct => db.CashRegisters.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, ct), cancellationToken);

    public Task<CashSession?> FindSessionAsync(Guid id, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(ct => db.CashSessions.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id, ct), cancellationToken);

    public Task<Result<T>> WithRegisterAsync<T>(
        Guid id, bool exclusive, Func<CashRegister?, CancellationToken, Task<Result<T>>> work, CancellationToken cancellationToken) =>
        InTransactionAsync(
            async ct =>
            {
                // Primero el bloqueo y después la lectura, que así ve lo que confirmó quien lo tenía.
                await (exclusive
                    ? db.Database.ExecuteSqlAsync($"SELECT 1 FROM receivables.cash_register WHERE tenant_id = {tenant.TenantId} AND id = {id} FOR UPDATE", ct)
                    : db.Database.ExecuteSqlAsync($"SELECT 1 FROM receivables.cash_register WHERE tenant_id = {tenant.TenantId} AND id = {id} FOR SHARE", ct));
                return await work(await db.CashRegisters.FirstOrDefaultAsync(r => r.Id == id, ct), ct);
            },
            cancellationToken);

    public Task<Result<T>> WithSessionAsync<T>(
        Guid id, bool exclusive, Func<CashSession?, CancellationToken, Task<Result<T>>> work, CancellationToken cancellationToken) =>
        InTransactionAsync(
            async ct =>
            {
                await (exclusive
                    ? db.Database.ExecuteSqlAsync($"SELECT 1 FROM receivables.cash_session WHERE tenant_id = {tenant.TenantId} AND id = {id} FOR UPDATE", ct)
                    : db.Database.ExecuteSqlAsync($"SELECT 1 FROM receivables.cash_session WHERE tenant_id = {tenant.TenantId} AND id = {id} FOR SHARE", ct));
                return await work(await db.CashSessions.FirstOrDefaultAsync(s => s.Id == id, ct), ct);
            },
            cancellationToken);

    public Task<IReadOnlyDictionary<string, decimal>> ExpectedAsync(Guid sessionId, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync<IReadOnlyDictionary<string, decimal>>(
            async ct =>
            {
                var moved = await db.CashMovements.AsNoTracking().Where(m => m.SessionId == sessionId)
                    .GroupBy(m => m.Currency)
                    .Select(g => new { Currency = g.Key, Amount = g.Sum(m => m.Kind == CashMovementKind.Out ? -m.Amount : m.Amount) })
                    .ToListAsync(ct);
                var cash = from payment in db.Payments
                           join line in db.PaymentLines on payment.Id equals line.PaymentId
                           where payment.CashSessionId == sessionId && line.Method == PaymentMethods.Cash
                           select line;
                var collected = await cash.GroupBy(l => l.Currency)
                    .Select(g => new { Currency = g.Key, Amount = g.Sum(l => l.Amount) }).ToListAsync(ct);

                // El impuesto sobre el pago se cobra además del importe de la línea y en su moneda (como en la exportación contable).
                var taxes = await (from line in cash join tax in db.PaymentTaxes on line.Id equals tax.LineId select new { line.Currency, tax.Amount })
                    .GroupBy(t => t.Currency).Select(g => new { Currency = g.Key, Amount = g.Sum(t => t.Amount) }).ToListAsync(ct);
                return moved.Concat(collected).Concat(taxes)
                    .GroupBy(a => a.Currency, StringComparer.Ordinal)
                    .ToDictionary(g => g.Key, g => g.Sum(a => a.Amount), StringComparer.Ordinal);
            },
            cancellationToken);

    public Task<bool> HasOpenSessionAsync(Guid registerId, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(
            ct => db.CashSessions.AnyAsync(s => s.RegisterId == registerId && s.ClosedAt == null, ct), cancellationToken);

    public void Add(object entity) => db.Add(entity);

    public void ExpectRowVersion(CashRegister register, uint rowVersion) => db.ExpectVersion(register, rowVersion);

    public async Task<Result> SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return Result.Success();
        }
        catch (DbUpdateException ex) when (Taken(ex) is { } error)
        {
            return Result.Failure(error);
        }
    }

    private static Error? Taken(DbUpdateException exception) =>
        exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } violation
            ? violation.ConstraintName switch
            {
                RegisterCodeIndex => ReceivablesErrors.RegisterCodeTaken,
                OpenByRegisterIndex => ReceivablesErrors.RegisterBusy,
                OpenByCashierIndex => ReceivablesErrors.CashierBusy,
                _ => null,
            }
            : null;

    /// <summary>Confirma si el resultado es correcto y revierte si no.</summary>
    private async Task<Result<T>> InTransactionAsync<T>(Func<CancellationToken, Task<Result<T>>> work, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var result = await work(cancellationToken);
        if (result.IsSuccess)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return result;
    }
}

/// <summary>Una caja con su versión y si alguien la está usando.</summary>
internal sealed record CashRegisterView(CashRegister Register, bool InUse, uint RowVersion);

/// <summary>Un turno con su caja; lo demás, solo en el detalle, y el conteo y los cobros solo si ya se cerró.</summary>
internal sealed record CashSessionView(
    CashSession Session, CashRegister Register, IReadOnlyList<CashMovement> Movements, IReadOnlyList<CashCount> Counts,
    IReadOnlyList<CashCollected> Collected);

/// <summary>Cobrado en el turno por medio de pago y moneda, sin impuestos sobre el pago.</summary>
/// <param name="Receipts">En cuántos recibos.</param>
internal sealed record CashCollected(string Method, string Currency, decimal Amount, int Receipts);

/// <summary>Filtro de turnos.</summary>
/// <param name="Status"><c>null</c> = todos.</param>
internal sealed record CashSessionFilter(Guid? BranchId, Guid? RegisterId, Guid? CashierId, CashSessionStatus? Status);

/// <summary>Lecturas de cajas y turnos, siempre dentro de las sucursales donde el usuario tiene el permiso.</summary>
internal sealed class CashQueries(ReceivablesDbContext db, IAccessControl access, ICurrentUser user)
{
    private static readonly Keyset<CashRegister> ByCode = Keyset.For<CashRegister>().Ascending(r => r.Code).Unique(r => r.Id);
    private static readonly Keyset<CashSession> Newest = Keyset.For<CashSession>().Unique(s => s.Id, descending: true);

    public async Task<CursorPage<CashRegisterView>> ListRegistersAsync(
        Guid? branchId, bool? active, PageRequest page, CancellationToken cancellationToken)
    {
        var allowed = await access.GetAllowedScopesAsync(ReceivablesPermissions.CashRegisterRead, DataScopeKind.Branch, cancellationToken);

        // Con seguimiento: la versión (xmin) es una propiedad sombra y sin él saldría con 0.
        var query = db.CashRegisters.WhereInScope(allowed, r => r.BranchId);
        query = branchId is null ? query : query.Where(r => r.BranchId == branchId);
        query = active is null ? query : query.Where(r => r.IsActive == active);
        return await db.ExecuteInTenantTransactionAsync(
            async ct =>
            {
                var found = await query.ToCursorPageAsync(ByCode, page, ct);
                var ids = found.Items.Select(r => r.Id).ToList();
                var busy = await db.CashSessions.AsNoTracking()
                    .Where(s => ids.Contains(s.RegisterId) && s.ClosedAt == null).Select(s => s.RegisterId).ToListAsync(ct);
                return found.Map(r => new CashRegisterView(r, busy.Contains(r.Id), db.GetVersion(r)));
            },
            cancellationToken);
    }

    /// <summary>La caja recién guardada, para responder a quien ya tenía permiso de administrarla.</summary>
    public Task<CashRegisterView> GetRegisterAsync(Guid id, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(
            async ct =>
            {
                var register = await db.CashRegisters.SingleAsync(r => r.Id == id, ct);
                var busy = await db.CashSessions.AnyAsync(s => s.RegisterId == id && s.ClosedAt == null, ct);
                return new CashRegisterView(register, busy, db.GetVersion(register));
            },
            cancellationToken);

    public async Task<CursorPage<CashSessionView>> ListSessionsAsync(CashSessionFilter filter, PageRequest page, CancellationToken cancellationToken)
    {
        var allowed = await access.GetAllowedScopesAsync(ReceivablesPermissions.CashSessionRead, DataScopeKind.Branch, cancellationToken);
        var query = db.CashSessions.AsNoTracking().WhereInScope(allowed, s => s.BranchId);
        query = filter.BranchId is null ? query : query.Where(s => s.BranchId == filter.BranchId);
        query = filter.RegisterId is null ? query : query.Where(s => s.RegisterId == filter.RegisterId);
        query = filter.CashierId is null ? query : query.Where(s => s.CashierId == filter.CashierId);
        query = filter.Status switch
        {
            CashSessionStatus.Open => query.Where(s => s.ClosedAt == null),
            CashSessionStatus.Closed => query.Where(s => s.ClosedAt != null && !s.NeedsReview),
            CashSessionStatus.PendingReview => query.Where(s => s.ClosedAt != null && s.NeedsReview && s.ReviewedAt == null),
            CashSessionStatus.Reviewed => query.Where(s => s.ReviewedAt != null),
            _ => query,
        };
        return await db.ExecuteInTenantTransactionAsync(
            async ct =>
            {
                var found = await query.ToCursorPageAsync(Newest, page, ct);
                var ids = found.Items.Select(s => s.RegisterId).Distinct().ToList();
                var registers = await db.CashRegisters.AsNoTracking().Where(r => ids.Contains(r.Id)).ToDictionaryAsync(r => r.Id, ct);
                return found.Map(s => new CashSessionView(s, registers[s.RegisterId], [], [], []));
            },
            cancellationToken);
    }

    /// <summary>El turno con sus movimientos; <c>null</c> si no existe o el usuario no lo puede ver. El suyo siempre lo ve.</summary>
    public async Task<CashSessionView?> FindSessionAsync(Guid id, CancellationToken cancellationToken)
    {
        var found = await DetailAsync(db.CashSessions.Where(s => s.Id == id), cancellationToken);
        return found is null || found.Session.CashierId == user.UserId ||
            (await access.AuthorizeAsync(
                ReceivablesPermissions.CashSessionRead, ReceivablesAccess.Branch(found.Session.BranchId), cancellationToken)).IsSuccess
            ? found
            : null;
    }

    /// <summary>El turno abierto de quien llama; <c>null</c> si no tiene.</summary>
    public Task<CashSessionView?> FindOwnOpenAsync(CancellationToken cancellationToken)
    {
        var me = user.UserId;
        return DetailAsync(db.CashSessions.Where(s => s.CashierId == me && s.ClosedAt == null), cancellationToken);
    }

    private Task<CashSessionView?> DetailAsync(IQueryable<CashSession> sessions, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(
            async ct =>
            {
                if (await sessions.AsNoTracking().FirstOrDefaultAsync(ct) is not { } session)
                {
                    return null;
                }

                return new CashSessionView(
                    session,
                    await db.CashRegisters.AsNoTracking().SingleAsync(r => r.Id == session.RegisterId, ct),
                    await db.CashMovements.AsNoTracking().Where(m => m.SessionId == session.Id)
                        .OrderBy(m => EF.Property<DateTimeOffset>(m, AuditColumns.CreatedAt)).ThenBy(m => m.Currency).ThenBy(m => m.Id).ToListAsync(ct),
                    await db.CashCounts.AsNoTracking().Where(c => c.SessionId == session.Id).OrderBy(c => c.Currency).ToListAsync(ct),
                    session.IsOpen ? [] : await CollectedAsync(session.Id, ct));
            },
            cancellationToken);

    private async Task<IReadOnlyList<CashCollected>> CollectedAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        var totals = await (from payment in db.Payments
                            join line in db.PaymentLines on payment.Id equals line.PaymentId
                            where payment.CashSessionId == sessionId
                            group line by new { line.Method, line.Currency } into g
                            select new { g.Key.Method, g.Key.Currency, Amount = g.Sum(l => l.Amount), Receipts = g.Select(l => l.PaymentId).Distinct().Count() })
            .ToListAsync(cancellationToken);
        return
        [
            .. totals.OrderBy(t => t.Method, StringComparer.Ordinal).ThenBy(t => t.Currency, StringComparer.Ordinal)
                .Select(t => new CashCollected(t.Method, t.Currency, t.Amount, t.Receipts)),
        ];
    }
}
