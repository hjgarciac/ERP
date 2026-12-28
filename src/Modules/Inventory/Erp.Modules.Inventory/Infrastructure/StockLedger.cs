using System.Data.Common;
using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Messaging;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Catalog.Contracts.Products;
using Erp.Modules.Inventory.Application;
using Erp.Modules.Inventory.Contracts;
using Erp.Modules.Inventory.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Inventory.Infrastructure;

/// <summary>
/// Escribe el libro, sus saldos y su costo. Un saldo cambia con un solo UPDATE condicionado: PostgreSQL bloquea la fila y
/// vuelve a comprobar la condición con lo que dejó quien llegó antes, así que la última unidad la obtiene solo uno.
/// <para>
/// Todas las operaciones bloquean en el mismo orden (periodos de las empresas, productos, lotes, reservas, saldos, series y
/// costos) y, dentro de cada uno, por su llave: dos documentos con las mismas líneas al revés se esperan en vez de
/// interbloquearse.
/// </para>
/// </summary>
internal sealed class StockLedger(
    ITenantContext tenant, ICurrentUser user, TimeProvider clock, ICatalogProductsApi catalog, ITenantConnectionFactory connections,
    IIntegrationEventPublisher events)
    : IStockLedger
{
    /// <summary>Tenants con reservas vencidas sin soltar.</summary>
    internal const string ExpiredSql =
        "SELECT 1 FROM inventory.stock_reservation WHERE tenant_id = $1 AND status = 'active' AND expires_at <= $2";

    private const string Savepoint = "stock_ledger";

    public Task<Result<StockMoved>> MoveAsync(PreparedStock prepared, DbTransaction transaction, CancellationToken cancellationToken) =>
        MoveManyAsync([prepared], transaction, cancellationToken);

    /// <summary>Quien llama debe guardar un DbContext en la misma transacción: ahí sale el aviso de los días que cambiaron.</summary>
    public async Task<Result<StockMoved>> MoveManyAsync(
        IReadOnlyList<PreparedStock> operations, DbTransaction transaction, CancellationToken cancellationToken)
    {
        if (operations.Count == 0 || operations.Any(o => o.Operation == StockOperation.Reserve))
        {
            throw new ArgumentException("Indique al menos una entrada, salida o transferencia.", nameof(operations));
        }

        var moved = await AtomicallyAsync(transaction, work => MoveAsync(work, operations), cancellationToken);
        if (moved.IsSuccess)
        {
            events.Publish(new StockDaysChanged([.. operations.SelectMany(o => o.Lines).SelectMany(DaysOf).Distinct()]));
        }

        return moved;
    }

    private static IEnumerable<StockDay> DaysOf(PreparedLine line)
    {
        yield return new StockDay(line.Cost.CompanyId, line.Place.WarehouseId, line.PostingDate);
        if (line is { To: { } destination, ToCost: { } cost })
        {
            yield return new StockDay(cost.CompanyId, destination.WarehouseId, line.PostingDate);
        }
    }

    public Task<Result<StockReserved>> ReserveAsync(
        PreparedStock prepared, DbTransaction transaction, CancellationToken cancellationToken) =>
        AtomicallyAsync(transaction, work => ReserveAsync(work, prepared), cancellationToken);

    public async Task<Result> ReleaseAsync(
        IReadOnlyCollection<Guid> reservationIds, DbTransaction transaction, CancellationToken cancellationToken)
    {
        var wanted = reservationIds.Distinct().ToArray();
        return await AtomicallyAsync(
            transaction,
            async work =>
            {
                var found = await work.LockReservationsAsync(wanted);
                if (found.Count < wanted.Length)
                {
                    return Result.Failure<int>(InventoryErrors.ReservationNotFound);
                }

                await work.CloseAsync([.. found.Values.Where(r => r.IsActive)], ReservationStatus.Released);
                return Result.Success(found.Count);
            },
            cancellationToken);
    }

    public async Task<int> ExpireAsync(int limit, CancellationToken cancellationToken)
    {
        await using var transaction = await connections.BeginTransactionAsync(cancellationToken);
        var work = Start(transaction.Transaction, cancellationToken);
        var expired = await work.LockExpiredAsync(limit);
        await work.CloseAsync(expired, ReservationStatus.Expired);
        await transaction.CommitAsync(cancellationToken);
        return expired.Count;
    }

    private async Task<Result<StockMoved>> MoveAsync(LedgerTransaction work, IReadOnlyList<PreparedStock> operations)
    {
        var lines = operations.SelectMany(o => o.Lines).ToList();
        if (await CheckPeriodsAsync(work, lines) is { } closed)
        {
            return Result.Failure<StockMoved>(closed);
        }

        if (await CheckTrackingAsync(work, lines) is { } changed)
        {
            return Result.Failure<StockMoved>(changed);
        }

        var lots = new Dictionary<(Guid ProductId, string Number), LotRow>();
        foreach (var operation in operations)
        {
            var resolved = await work.ResolveLotsAsync(operation);
            if (resolved.IsFailure)
            {
                return Result.Failure<StockMoved>(resolved.Error);
            }

            foreach (var (key, lot) in resolved.Value)
            {
                lots[key] = lot;
            }
        }

        var movements = operations.SelectMany(o => o.Lines.SelectMany(line => Movements(o, line, lots))).ToList();
        var consumed = await ConsumeReservationsAsync(work, movements);
        if (consumed.IsFailure)
        {
            return Result.Failure<StockMoved>(consumed.Error);
        }

        if (await work.ChangeBalancesAsync(BalanceChanges(movements, consumed.Value, lines, lots)) is { } change)
        {
            var line = movements.First(m => m.Key == change.Key && m.QtyBase < 0).Line;
            return Result.Failure<StockMoved>(await InsufficientAsync(work, change, line));
        }

        var serials = new Dictionary<(Guid ProductId, string Number), Guid>();
        foreach (var operation in operations)
        {
            var moved = await work.MoveSerialsAsync(operation, lots);
            if (moved.IsFailure)
            {
                return Result.Failure<StockMoved>(moved.Error);
            }

            foreach (var (key, id) in moved.Value)
            {
                serials[key] = id;
            }
        }

        var costed = await new LedgerCosting(work).ValueAsync(movements);
        await work.InsertMovementsAsync(operations[0].Source, movements, costed, serials);
        return Result.Success(new StockMoved([.. operations.SelectMany(o => Warnings(o, lots))])
        {
            Costs = [.. LineCosts(movements, costed)],
        });
    }

    private async Task<Result<StockReserved>> ReserveAsync(LedgerTransaction work, PreparedStock prepared)
    {
        if (await CheckTrackingAsync(work, prepared.Lines) is { } changed)
        {
            return Result.Failure<StockReserved>(changed);
        }

        var lots = await work.ResolveLotsAsync(prepared);
        if (lots.IsFailure)
        {
            return Result.Failure<StockReserved>(lots.Error);
        }

        var lines = prepared.Lines.Select(l => (Line: l, Key: StockKey.Of(l, l.Place, lots.Value))).ToList();
        foreach (var group in lines.GroupBy(l => l.Key).OrderBy(g => g.Key))
        {
            var quantity = group.Sum(l => l.Line.QtyBase);
            if (!await work.ReserveBalanceAsync(group.Key, quantity))
            {
                return Result.Failure<StockReserved>(
                    await InsufficientAsync(work, new BalanceChange(group.Key, -quantity, 0, false), group.First().Line));
            }
        }

        var ids = await work.InsertReservationsAsync(prepared, lines);
        return Result.Success(new StockReserved(ids, Warnings(prepared, lots.Value)));
    }

    /// <summary>
    /// Ninguna fecha puede caer en un periodo cerrado de su empresa. El candado compartido hace esperar al cierre que esté
    /// en curso, y el cierre espera a los documentos en curso: nada se cuela en un periodo mientras se congela.
    /// </summary>
    private static async Task<Error?> CheckPeriodsAsync(LedgerTransaction work, List<PreparedLine> lines)
    {
        var dates = lines.Select(l => (l.Cost.CompanyId, l.PostingDate))
            .Concat(lines.Where(l => l.ToCost is not null).Select(l => (l.ToCost!.Value.CompanyId, l.PostingDate)))
            .ToList();
        var closed = await work.LockPeriodsAsync([.. dates.Select(d => d.CompanyId).Distinct()], exclusive: false);
        foreach (var (company, date) in dates)
        {
            if (closed.TryGetValue(company, out var through) && date <= through)
            {
                return InventoryErrors.PeriodClosed.With("closedThrough", through);
            }
        }

        return null;
    }

    /// <summary>
    /// Nadie puede cambiar el control de esos productos hasta que termine la transacción; si cambió desde que se preparó la
    /// operación, se rechaza.
    /// </summary>
    private async Task<Error?> CheckTrackingAsync(LedgerTransaction work, IEnumerable<PreparedLine> lines)
    {
        var products = lines.Select(l => l.Product).DistinctBy(p => p.Id).ToList();
        await work.LockProductsAsync([.. products.Select(p => p.Id)], exclusive: false);
        var current = await catalog.ReadStockTrackingAsync([.. products.Select(p => p.Id)], work.Transaction, work.Cancellation);
        return products.FirstOrDefault(p => current.GetValueOrDefault(p.Id) != p.Tracking) is { } changed
            ? InventoryErrors.ProductChanged.With("sku", changed.Sku)
            : null;
    }

    private static IEnumerable<NewMovement> Movements(
        PreparedStock prepared, PreparedLine line, IReadOnlyDictionary<(Guid ProductId, string Number), LotRow> lots)
    {
        var origin = StockKey.Of(line, line.Place, lots);
        if (prepared.Operation == StockOperation.Receive)
        {
            yield return new NewMovement(line, origin, prepared.Kind!.Value, line.Quantity, line.QtyBase, line.Cost);
            yield break;
        }

        var issue = new NewMovement(line, origin, prepared.Kind!.Value, -line.Quantity, -line.QtyBase, line.Cost);
        yield return issue;
        if (line.To is { } destination)
        {
            yield return new NewMovement(
                line, StockKey.Of(line, destination, lots), MovementKind.TransferIn, line.Quantity, line.QtyBase, line.ToCost!.Value)
            {
                Pair = issue,
            };
        }
    }

    /// <summary>Lo que cambia en cada saldo, incluido lo que viene en camino, en el orden en que se bloquean.</summary>
    private static IEnumerable<BalanceChange> BalanceChanges(
        List<NewMovement> movements,
        IReadOnlyDictionary<NewMovement, decimal> consumed,
        List<PreparedLine> lines,
        IReadOnlyDictionary<(Guid ProductId, string Number), LotRow> lots)
    {
        var inTransit = lines.Where(l => l.InTransit is not null)
            .GroupBy(l => StockKey.Of(l, l.InTransit!.Value.Place, lots))
            .ToDictionary(g => g.Key, g => g.Sum(l => l.InTransit!.Value.Delta));
        var changes = movements.GroupBy(m => m.Key).ToDictionary(
            g => g.Key,
            g => new BalanceChange(
                g.Key, g.Sum(m => m.QtyBase), g.Sum(m => consumed.GetValueOrDefault(m)), g.First().Line.AllowNegative)
            {
                InTransit = inTransit.GetValueOrDefault(g.Key),
            });
        foreach (var (key, delta) in inTransit.Where(t => !changes.ContainsKey(t.Key)))
        {
            changes[key] = new BalanceChange(key, 0, 0, true) { InTransit = delta };
        }

        return changes.Values.OrderBy(c => c.Key);
    }

    /// <summary>Cuánto de cada salida estaba reservado. Se bloquean las reservas, así que nadie más las consume ni las suelta.</summary>
    private static async Task<Result<IReadOnlyDictionary<NewMovement, decimal>>> ConsumeReservationsAsync(
        LedgerTransaction work, List<NewMovement> movements)
    {
        var taken = new Dictionary<NewMovement, decimal>(ReferenceEqualityComparer.Instance);
        var wanted = movements.Where(m => m.QtyBase < 0 && m.Line.ReservationId is not null).ToList();
        if (wanted.Count == 0)
        {
            return Result.Success<IReadOnlyDictionary<NewMovement, decimal>>(taken);
        }

        var reservations = await work.LockReservationsAsync([.. wanted.Select(m => m.Line.ReservationId!.Value).Distinct()]);
        var remaining = reservations.ToDictionary(r => r.Key, r => r.Value.Remaining);
        foreach (var movement in wanted)
        {
            var id = movement.Line.ReservationId!.Value;
            var error = !reservations.TryGetValue(id, out var reservation) ? InventoryErrors.ReservationNotFound
                : !reservation.IsActive ? InventoryErrors.ReservationNotActive
                : reservation.Key != movement.Key ? InventoryErrors.ReservationMismatch
                : null;
            if (error is not null)
            {
                return Result.Failure<IReadOnlyDictionary<NewMovement, decimal>>(OnLine(error, movement.Line));
            }

            taken[movement] = Math.Min(remaining[id], -movement.QtyBase);
            remaining[id] -= taken[movement];
        }

        await work.ConsumeAsync([.. remaining.Select(r => (r.Key, reservations[r.Key].Remaining - r.Value))]);
        return Result.Success<IReadOnlyDictionary<NewMovement, decimal>>(taken);
    }

    /// <summary>Por línea: lo que salió (o, en una entrada, lo que entró).</summary>
    private static IEnumerable<StockLineCost> LineCosts(List<NewMovement> movements, IReadOnlyDictionary<NewMovement, CostedValue> costed) =>
        movements
            .Where(m => m.Kind != MovementKind.TransferIn)
            .Select(m => new StockLineCost(
                m.Line.Index, Math.Abs(m.QtyBase), Math.Abs(costed[m].Value), CostRounding.UnitCostOf(costed[m].Value, m.QtyBase)));

    private static async Task<Error> InsufficientAsync(LedgerTransaction work, BalanceChange change, PreparedLine line) =>
        OnLine(InventoryErrors.InsufficientStock, line)
            .With("warehouse", line.WarehouseCode)
            .With("unit", line.Product.BaseUnit)
            .With("available", await work.ReadAvailableAsync(change.Key) + change.FromReservation)
            .With("requested", -change.Delta);

    private static List<StockWarning> Warnings(
        PreparedStock prepared, IReadOnlyDictionary<(Guid ProductId, string Number), LotRow> lots) =>
    [
        .. prepared.Lines
            .Where(l => l.LotNumber is not null)
            .Select(l => (Line: l, Lot: lots[(l.Product.Id, l.LotNumber!)]))
            .Where(x => Fefo.IsExpired(x.Lot.ExpiresOn, x.Line.PostingDate))
            .Select(x => new StockWarning(
                StockWarning.LotExpired, x.Line.Index, x.Line.Product.Sku, x.Lot.Number, x.Lot.ExpiresOn!.Value)),
    ];

    internal static Error OnLine(Error error, PreparedLine line) => error.With("line", line.Index + 1).With("sku", line.Product.Sku);

    /// <summary>
    /// Si la operación falla, deshace lo que alcanzó a hacer: aunque quien llama confirmara su transacción por error, los
    /// saldos seguirían siendo la suma de los movimientos.
    /// </summary>
    private async Task<Result<T>> AtomicallyAsync<T>(
        DbTransaction transaction, Func<LedgerTransaction, Task<Result<T>>> operation, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        var work = Start(transaction, cancellationToken);
        await transaction.SaveAsync(Savepoint, cancellationToken);
        var result = await operation(work);
        if (result.IsFailure)
        {
            await transaction.RollbackAsync(Savepoint, cancellationToken);
        }

        await transaction.ReleaseAsync(Savepoint, cancellationToken);
        return result;
    }

    private LedgerTransaction Start(DbTransaction transaction, CancellationToken cancellationToken) => new(
        transaction,
        tenant.TenantId ?? throw new InvalidOperationException("No hay tenant en el contexto."),
        user.UserId,
        clock.GetUtcNow(),
        cancellationToken);
}
