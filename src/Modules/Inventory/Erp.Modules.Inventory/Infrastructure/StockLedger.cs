using System.Data.Common;
using Dapper;
using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Catalog.Contracts.Products;
using Erp.Modules.Inventory.Application;
using Erp.Modules.Inventory.Contracts;
using Erp.Modules.Inventory.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Inventory.Infrastructure;

/// <summary>
/// Escribe el libro y sus saldos. Un saldo cambia con un solo UPDATE condicionado: PostgreSQL bloquea la fila y vuelve a
/// comprobar la condición con lo que dejó quien llegó antes, así que la última unidad la obtiene solo uno.
/// <para>
/// Todas las operaciones bloquean en el mismo orden (productos, lotes, reservas, saldos, series) y, dentro de cada uno, por su
/// llave: dos documentos con las mismas líneas al revés se esperan en vez de interbloquearse.
/// </para>
/// </summary>
internal sealed class StockLedger(
    ITenantContext tenant, ICurrentUser user, TimeProvider clock, ICatalogProductsApi catalog, ITenantConnectionFactory connections)
    : IStockLedger
{
    private const string Savepoint = "stock_ledger";

    public Task<Result<StockMoved>> MoveAsync(PreparedStock prepared, DbTransaction transaction, CancellationToken cancellationToken) =>
        AtomicallyAsync(transaction, work => MoveAsync(work, prepared), cancellationToken);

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

    private async Task<Result<StockMoved>> MoveAsync(LedgerTransaction work, PreparedStock prepared)
    {
        if (await CheckTrackingAsync(work, prepared) is { } changed)
        {
            return Result.Failure<StockMoved>(changed);
        }

        var lots = await work.ResolveLotsAsync(prepared);
        if (lots.IsFailure)
        {
            return Result.Failure<StockMoved>(lots.Error);
        }

        var movements = prepared.Lines.SelectMany(line => Movements(prepared, line, lots.Value)).ToList();
        var consumed = await ConsumeReservationsAsync(work, movements);
        if (consumed.IsFailure)
        {
            return Result.Failure<StockMoved>(consumed.Error);
        }

        foreach (var change in movements
                     .GroupBy(m => m.Key)
                     .OrderBy(g => g.Key)
                     .Select(g => new BalanceChange(
                         g.Key, g.Sum(m => m.QtyBase), g.Sum(m => consumed.Value.GetValueOrDefault(m)), g.First().Line.AllowNegative)))
        {
            if (!await work.ChangeBalanceAsync(change))
            {
                var line = movements.First(m => m.Key == change.Key && m.QtyBase < 0).Line;
                return Result.Failure<StockMoved>(await InsufficientAsync(work, change, line));
            }
        }

        var serials = await work.MoveSerialsAsync(prepared, lots.Value);
        if (serials.IsFailure)
        {
            return Result.Failure<StockMoved>(serials.Error);
        }

        await work.InsertMovementsAsync(prepared, movements, serials.Value);
        return Result.Success(new StockMoved(Warnings(prepared, lots.Value)));
    }

    private async Task<Result<StockReserved>> ReserveAsync(LedgerTransaction work, PreparedStock prepared)
    {
        if (await CheckTrackingAsync(work, prepared) is { } changed)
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
    /// Nadie puede cambiar el control de esos productos hasta que termine la transacción; si cambió desde que se preparó la
    /// operación, se rechaza.
    /// </summary>
    private async Task<Error?> CheckTrackingAsync(LedgerTransaction work, PreparedStock prepared)
    {
        var products = prepared.Lines.Select(l => l.Product).DistinctBy(p => p.Id).ToList();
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
            yield return new NewMovement(line, origin, prepared.Kind!.Value, line.Quantity, line.QtyBase);
            yield break;
        }

        yield return new NewMovement(line, origin, prepared.Kind!.Value, -line.Quantity, -line.QtyBase);
        if (line.To is { } destination)
        {
            yield return new NewMovement(
                line, StockKey.Of(line, destination, lots), MovementKind.TransferIn, line.Quantity, line.QtyBase);
        }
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
