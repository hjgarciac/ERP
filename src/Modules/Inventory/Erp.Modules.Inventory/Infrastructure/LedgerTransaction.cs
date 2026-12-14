using System.Data.Common;
using Dapper;
using Erp.Modules.Inventory.Application;
using Erp.Modules.Inventory.Contracts;
using Erp.Modules.Inventory.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Inventory.Infrastructure;

/// <summary>El SQL del libro, sobre la transacción de un documento.</summary>
internal sealed class LedgerTransaction(
    DbTransaction transaction, Guid tenantId, Guid userId, DateTimeOffset now, CancellationToken cancellationToken)
{
    private const string BalanceKey =
        """
        tenant_id = @Tenant AND product_id = @ProductId AND warehouse_id = @WarehouseId
        AND location_id IS NOT DISTINCT FROM @LocationId AND lot_id IS NOT DISTINCT FROM @LotId
        """;

    private const string ReservationColumns = "id, product_id, warehouse_id, location_id, lot_id, remaining, status";

    private readonly DbConnection _connection = transaction.Connection
        ?? throw new InvalidOperationException("La transacción ya terminó: las existencias se mueven dentro de ella.");

    public DbTransaction Transaction => transaction;

    public CancellationToken Cancellation => cancellationToken;

    /// <summary>
    /// Compartido para mover existencias, exclusivo para cambiar cómo se controlan: así la primera entrada de un producto no se
    /// cruza con activar sus lotes. Se suelta al terminar la transacción.
    /// </summary>
    public Task LockProductsAsync(IEnumerable<Guid> productIds, bool exclusive) =>
        ExecuteAsync(
            $"""
            SELECT pg_advisory_xact_lock{(exclusive ? string.Empty : "_shared")}(
                       hashtextextended('inventory:' || @Tenant || ':product:' || id, 0))
              FROM unnest(@Ids) WITH ORDINALITY AS wanted(id, position) ORDER BY position
            """,
            new { Tenant = tenantId.ToString(), Ids = productIds.Distinct().Order().ToArray() });

    /// <summary>Lotes de las líneas; en una entrada crea los que falten.</summary>
    public async Task<Result<IReadOnlyDictionary<(Guid ProductId, string Number), LotRow>>> ResolveLotsAsync(PreparedStock prepared)
    {
        var lines = prepared.Lines.Where(l => l.LotNumber is not null).ToList();
        var found = await ReadLotsAsync(lines);
        if (prepared.Operation == StockOperation.Receive)
        {
            foreach (var line in lines)
            {
                if (line.Product.TracksExpiry && line.ExpiresOn is null && found.GetValueOrDefault(KeyOf(line))?.ExpiresOn is null)
                {
                    return Fail(InventoryErrors.LotExpiryRequired, line);
                }
            }

            var unsaved = lines
                .Where(l => !found.TryGetValue(KeyOf(l), out var lot) || (lot.ExpiresOn is null && l.ExpiresOn is not null))
                .DistinctBy(KeyOf).OrderBy(KeyOf).ToList();
            if (unsaved.Count > 0)
            {
                await SaveLotsAsync(unsaved);
                found = await ReadLotsAsync(lines);
            }
        }

        foreach (var line in lines)
        {
            if (!found.TryGetValue(KeyOf(line), out var lot))
            {
                return Fail(InventoryErrors.LotNotFound, line);
            }

            if (line.ExpiresOn is { } expected && expected != lot.ExpiresOn)
            {
                return Fail(InventoryErrors.LotExpiryMismatch.With("expiresOn", lot.ExpiresOn), line);
            }
        }

        return Result.Success<IReadOnlyDictionary<(Guid, string), LotRow>>(found);

        static (Guid, string) KeyOf(PreparedLine line) => (line.Product.Id, line.LotNumber!);

        static Result<IReadOnlyDictionary<(Guid, string), LotRow>> Fail(Error error, PreparedLine line) =>
            Result.Failure<IReadOnlyDictionary<(Guid, string), LotRow>>(StockLedger.OnLine(error.With("lot", line.LotNumber), line));
    }

    /// <summary>Por id, que es el orden en que las bloquean todos.</summary>
    public Task<Dictionary<Guid, ReservationRow>> LockReservationsAsync(Guid[] ids) =>
        ReadReservationsAsync(
            $"SELECT {ReservationColumns} FROM inventory.stock_reservation WHERE tenant_id = @Tenant AND id = ANY(@Ids) ORDER BY id FOR UPDATE",
            new { Tenant = tenantId, Ids = ids });

    /// <summary>Las que otro proceso tenga bloqueadas se dejan: se están despachando o soltando.</summary>
    public async Task<IReadOnlyCollection<ReservationRow>> LockExpiredAsync(int limit) =>
        (await ReadReservationsAsync(
            $"""
            SELECT {ReservationColumns} FROM inventory.stock_reservation
             WHERE tenant_id = @Tenant AND status = 'active' AND expires_at <= @Now
             ORDER BY expires_at LIMIT @Limit FOR UPDATE SKIP LOCKED
            """,
            new { Tenant = tenantId, Now = now, Limit = limit })).Values;

    /// <param name="consumed">Cuánto se despachó de cada reserva.</param>
    public Task ConsumeAsync(IReadOnlyCollection<(Guid Id, decimal Quantity)> consumed) =>
        ExecuteAsync(
            """
            UPDATE inventory.stock_reservation AS r
               SET remaining = r.remaining - c.quantity,
                   status = CASE WHEN r.remaining = c.quantity THEN 'consumed' ELSE r.status END,
                   updated_at = @Now, updated_by = @User
              FROM unnest(@Ids, @Quantities) AS c(id, quantity)
             WHERE r.tenant_id = @Tenant AND r.id = c.id AND c.quantity > 0
            """,
            new
            {
                Tenant = tenantId, Now = now, User = userId,
                Ids = consumed.Select(c => c.Id).ToArray(), Quantities = consumed.Select(c => c.Quantity).ToArray(),
            });

    /// <summary>Cierra reservas ya bloqueadas y devuelve a disponible lo que les quedaba.</summary>
    public async Task CloseAsync(IReadOnlyCollection<ReservationRow> reservations, ReservationStatus status)
    {
        if (reservations.Count == 0)
        {
            return;
        }

        foreach (var group in reservations.GroupBy(r => r.Key).OrderBy(g => g.Key))
        {
            await ExecuteAsync(
                $"UPDATE inventory.stock_balance SET reserved = reserved - @Quantity, updated_at = @Now, updated_by = @User WHERE {BalanceKey}",
                OnBalance(group.Key, new { Quantity = group.Sum(r => r.Remaining) }));
        }

        await ExecuteAsync(
            """
            UPDATE inventory.stock_reservation SET remaining = 0, status = @Status, updated_at = @Now, updated_by = @User
             WHERE tenant_id = @Tenant AND id = ANY(@Ids)
            """,
            new
            {
                Tenant = tenantId, Now = now, User = userId, Status = InventoryNames.Of(status),
                Ids = reservations.Select(r => r.Id).ToArray(),
            });
    }

    /// <returns><c>false</c> si no alcanza: no se cambió nada.</returns>
    public async Task<bool> ChangeBalanceAsync(BalanceChange change)
    {
        var parameters = OnBalance(change.Key, new { change.Delta, change.FromReservation, Id = Guid.CreateVersion7() });
        if (change.Delta < 0 && !change.AllowNegative)
        {
            // Sin reserva propia equivale a on_hand - reserved >= cantidad.
            return await ExecuteAsync(
                $"""
                UPDATE inventory.stock_balance
                   SET on_hand = on_hand + @Delta, reserved = reserved - @FromReservation, updated_at = @Now, updated_by = @User
                 WHERE {BalanceKey} AND on_hand + @Delta >= reserved - @FromReservation
                """,
                parameters) == 1;
        }

        await ExecuteAsync(
            """
            INSERT INTO inventory.stock_balance AS b
                   (tenant_id, id, product_id, warehouse_id, location_id, lot_id, on_hand, reserved, in_transit, created_at, created_by)
            VALUES (@Tenant, @Id, @ProductId, @WarehouseId, @LocationId, @LotId, @Delta, 0, 0, @Now, @User)
            ON CONFLICT (tenant_id, product_id, warehouse_id, location_id, lot_id) DO UPDATE
               SET on_hand = b.on_hand + @Delta, reserved = b.reserved - @FromReservation, updated_at = @Now, updated_by = @User
            """,
            parameters);
        return true;
    }

    /// <returns><c>false</c> si no alcanza: no se cambió nada.</returns>
    public async Task<bool> ReserveBalanceAsync(StockKey key, decimal quantity) =>
        await ExecuteAsync(
            $"""
            UPDATE inventory.stock_balance SET reserved = reserved + @Quantity, updated_at = @Now, updated_by = @User
             WHERE {BalanceKey} AND on_hand - reserved >= @Quantity
            """,
            OnBalance(key, new { Quantity = quantity })) == 1;

    public Task<decimal> ReadAvailableAsync(StockKey key) =>
        _connection.ExecuteScalarAsync<decimal>(Command(
            $"SELECT COALESCE(sum(on_hand - reserved), 0) FROM inventory.stock_balance WHERE {BalanceKey}", OnBalance(key, null)));

    public async Task<IReadOnlyList<Guid>> InsertReservationsAsync(
        PreparedStock prepared, IReadOnlyList<(PreparedLine Line, StockKey Key)> lines)
    {
        var ids = lines.Select(_ => Guid.CreateVersion7()).ToArray();
        await ExecuteAsync(
            """
            INSERT INTO inventory.stock_reservation
                   (tenant_id, id, product_id, warehouse_id, location_id, lot_id, quantity, remaining, status, source_type, source_id,
                    source_line_id, expires_at, created_at, created_by)
            SELECT @Tenant, r.id, r.product_id, r.warehouse_id, r.location_id, r.lot_id, r.quantity, r.quantity, 'active', @SourceType,
                   @SourceId, r.source_line_id, @ExpiresAt, @Now, @User
              FROM unnest(@Ids, @Products, @Warehouses, @Locations, @Lots, @Quantities, @SourceLines)
                   AS r(id, product_id, warehouse_id, location_id, lot_id, quantity, source_line_id)
            """,
            new
            {
                Tenant = tenantId, Now = now, User = userId, SourceType = prepared.Source.Type, SourceId = prepared.Source.DocumentId,
                prepared.ExpiresAt, Ids = ids,
                Products = lines.Select(l => l.Key.ProductId).ToArray(), Warehouses = lines.Select(l => l.Key.WarehouseId).ToArray(),
                Locations = lines.Select(l => l.Key.LocationId).ToArray(), Lots = lines.Select(l => l.Key.LotId).ToArray(),
                Quantities = lines.Select(l => l.Line.QtyBase).ToArray(), SourceLines = lines.Select(l => l.Line.SourceLineId).ToArray(),
            });
        return ids;
    }

    /// <summary>Mueve cada serie y devuelve su id.</summary>
    public async Task<Result<IReadOnlyDictionary<(Guid ProductId, string Number), Guid>>> MoveSerialsAsync(
        PreparedStock prepared, IReadOnlyDictionary<(Guid ProductId, string Number), LotRow> lots)
    {
        var serials = prepared.Lines
            .SelectMany(l => l.Serials.Select(number => (Line: l, Number: number, Key: StockKey.Of(l, l.Place, lots))))
            .OrderBy(s => (s.Key.ProductId, s.Number)).ToList();
        var moved = new Dictionary<(Guid, string), Guid>();
        if (serials.Count == 0)
        {
            return Result.Success<IReadOnlyDictionary<(Guid, string), Guid>>(moved);
        }

        var isReceipt = prepared.Operation == StockOperation.Receive;
        await using (var reader = await _connection.ExecuteReaderAsync(Command(
            isReceipt ? ReceiveSerialsSql : IssueSerialsSql,
            new
            {
                Tenant = tenantId, Now = now, User = userId,
                // Una que ya salió solo vuelve porque la devuelven o porque salió por error.
                CanReturn = prepared.Kind is MovementKind.SaleReturn or MovementKind.Adjustment,
                Status = InventoryNames.Of(prepared.Operation == StockOperation.Issue ? SerialStatus.Issued : SerialStatus.InStock),
                Ids = serials.Select(_ => Guid.CreateVersion7()).ToArray(),
                Products = serials.Select(s => s.Key.ProductId).ToArray(), Numbers = serials.Select(s => s.Number).ToArray(),
                Warehouses = serials.Select(s => s.Key.WarehouseId).ToArray(), Locations = serials.Select(s => s.Key.LocationId).ToArray(),
                Lots = serials.Select(s => s.Key.LotId).ToArray(),
                ToWarehouses = serials.Select(s => s.Line.To?.WarehouseId).ToArray(),
                ToLocations = serials.Select(s => s.Line.To?.LocationId).ToArray(),
            })))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                moved[(reader.GetGuid(1), reader.GetString(2))] = reader.GetGuid(0);
            }
        }

        if (serials.FirstOrDefault(s => !moved.ContainsKey((s.Key.ProductId, s.Number))) is { Line: { } line } rejected)
        {
            var error = isReceipt ? InventoryErrors.SerialDuplicated : InventoryErrors.SerialNotAvailable;
            return Result.Failure<IReadOnlyDictionary<(Guid, string), Guid>>(
                StockLedger.OnLine(error.With("serial", rejected.Number), line));
        }

        return Result.Success<IReadOnlyDictionary<(Guid, string), Guid>>(moved);
    }

    public Task InsertMovementsAsync(
        PreparedStock prepared, IEnumerable<NewMovement> movements, IReadOnlyDictionary<(Guid ProductId, string Number), Guid> serials)
    {
        // Una serie es una unidad base: su movimiento se registra en ella, no en la unidad del documento.
        var rows = movements.SelectMany(m => m.Line.Serials.Count == 0
            ? [(Movement: m, SerialId: (Guid?)null, m.Quantity, m.Line.Unit, m.QtyBase)]
            : m.Line.Serials.Select(s => (
                Movement: m, SerialId: (Guid?)serials[(m.Key.ProductId, s)], Quantity: (decimal)Math.Sign(m.QtyBase),
                Unit: m.Line.Product.BaseUnit, QtyBase: (decimal)Math.Sign(m.QtyBase)))).ToList();
        return ExecuteAsync(
            """
            INSERT INTO inventory.stock_movement
                   (tenant_id, created_at, product_id, warehouse_id, location_id, lot_id, serial_id, kind, quantity, unit, qty_base,
                    unit_cost, source_type, source_id, source_line_id, posting_date, rule_set_id, created_by)
            SELECT @Tenant, @Now, m.product_id, m.warehouse_id, m.location_id, m.lot_id, m.serial_id, m.kind, m.quantity, m.unit, m.qty_base,
                   m.unit_cost, @SourceType, @SourceId, m.source_line_id, m.posting_date, m.rule_set_id, @User
              FROM unnest(@Products, @Warehouses, @Locations, @Lots, @Serials, @Kinds, @Quantities, @Units, @QtyBases, @UnitCosts, @SourceLines,
                          @PostingDates, @RuleSets) WITH ORDINALITY
                   AS m(product_id, warehouse_id, location_id, lot_id, serial_id, kind, quantity, unit, qty_base, unit_cost, source_line_id,
                        posting_date, rule_set_id, position)
             ORDER BY m.position
            """,
            new
            {
                Tenant = tenantId, Now = now, User = userId, SourceType = prepared.Source.Type, SourceId = prepared.Source.DocumentId,
                Products = rows.Select(r => r.Movement.Key.ProductId).ToArray(),
                Warehouses = rows.Select(r => r.Movement.Key.WarehouseId).ToArray(),
                Locations = rows.Select(r => r.Movement.Key.LocationId).ToArray(),
                Lots = rows.Select(r => r.Movement.Key.LotId).ToArray(),
                Serials = rows.Select(r => r.SerialId).ToArray(),
                Kinds = rows.Select(r => InventoryNames.Of(r.Movement.Kind)).ToArray(),
                Quantities = rows.Select(r => r.Quantity).ToArray(), Units = rows.Select(r => r.Unit).ToArray(),
                QtyBases = rows.Select(r => r.QtyBase).ToArray(), UnitCosts = rows.Select(r => r.Movement.Line.UnitCost).ToArray(),
                SourceLines = rows.Select(r => r.Movement.Line.SourceLineId).ToArray(),
                PostingDates = rows.Select(r => r.Movement.Line.PostingDate).ToArray(),
                RuleSets = rows.Select(r => r.Movement.Line.RuleSetId).ToArray(),
            });
    }

    /// <summary>La serie debe estar justo donde dice la línea. En una transferencia sigue en existencias, en el destino.</summary>
    private const string IssueSerialsSql =
        """
        UPDATE inventory.serial AS s
           SET status = @Status, warehouse_id = m.to_warehouse_id, location_id = m.to_location_id, updated_at = @Now, updated_by = @User
          FROM unnest(@Products, @Numbers, @Warehouses, @Locations, @Lots, @ToWarehouses, @ToLocations)
               AS m(product_id, number, warehouse_id, location_id, lot_id, to_warehouse_id, to_location_id)
         WHERE s.tenant_id = @Tenant AND s.product_id = m.product_id AND s.number = m.number AND s.status = 'in_stock'
           AND s.warehouse_id = m.warehouse_id AND s.location_id IS NOT DISTINCT FROM m.location_id AND s.lot_id IS NOT DISTINCT FROM m.lot_id
        RETURNING s.id, s.product_id, s.number
        """;

    /// <summary>De dos entradas simultáneas de la misma serie, la segunda espera en el índice único y no devuelve fila.</summary>
    private const string ReceiveSerialsSql =
        """
        INSERT INTO inventory.serial AS s
               (tenant_id, id, product_id, number, status, lot_id, warehouse_id, location_id, created_at, created_by)
        SELECT @Tenant, m.id, m.product_id, m.number, @Status, m.lot_id, m.warehouse_id, m.location_id, @Now, @User
          FROM unnest(@Ids, @Products, @Numbers, @Warehouses, @Locations, @Lots) WITH ORDINALITY
               AS m(id, product_id, number, warehouse_id, location_id, lot_id, position)
         ORDER BY m.position
        ON CONFLICT (tenant_id, product_id, number) DO UPDATE
           SET status = EXCLUDED.status, lot_id = EXCLUDED.lot_id, warehouse_id = EXCLUDED.warehouse_id, location_id = EXCLUDED.location_id,
               updated_at = @Now, updated_by = @User
         WHERE s.status = 'issued' AND @CanReturn
        RETURNING s.id, s.product_id, s.number
        """;

    private async Task<Dictionary<(Guid ProductId, string Number), LotRow>> ReadLotsAsync(List<PreparedLine> lines)
    {
        var found = new Dictionary<(Guid, string), LotRow>();
        if (lines.Count == 0)
        {
            return found;
        }

        await using var reader = await _connection.ExecuteReaderAsync(Command(
            """
            SELECT DISTINCT l.id, l.product_id, l.number, l.expires_on
              FROM unnest(@Products, @Numbers) AS wanted(product_id, number)
              JOIN inventory.lot AS l ON l.tenant_id = @Tenant AND l.product_id = wanted.product_id AND l.number = wanted.number
            """,
            new
            {
                Tenant = tenantId,
                Products = lines.Select(l => l.Product.Id).ToArray(), Numbers = lines.Select(l => l.LotNumber!).ToArray(),
            }));
        while (await reader.ReadAsync(cancellationToken))
        {
            var lot = new LotRow(
                reader.GetGuid(0), reader.GetGuid(1), reader.GetString(2),
                await reader.IsDBNullAsync(3, cancellationToken) ? null : await reader.GetFieldValueAsync<DateOnly>(3, cancellationToken));
            found[(lot.ProductId, lot.Number)] = lot;
        }

        return found;
    }

    /// <summary>Al que existía sin vencimiento, porque el producto no lo controlaba, se le pone.</summary>
    private Task<int> SaveLotsAsync(List<PreparedLine> lines) =>
        ExecuteAsync(
            """
            INSERT INTO inventory.lot AS l (tenant_id, id, product_id, number, expires_on, created_at, created_by)
            SELECT @Tenant, n.id, n.product_id, n.number, n.expires_on, @Now, @User
              FROM unnest(@Ids, @Products, @Numbers, @Expiries) WITH ORDINALITY AS n(id, product_id, number, expires_on, position)
             ORDER BY n.position
            ON CONFLICT (tenant_id, product_id, number) DO UPDATE
               SET expires_on = EXCLUDED.expires_on, updated_at = @Now, updated_by = @User
             WHERE l.expires_on IS NULL AND EXCLUDED.expires_on IS NOT NULL
            """,
            new
            {
                Tenant = tenantId, Now = now, User = userId, Ids = lines.Select(_ => Guid.CreateVersion7()).ToArray(),
                Products = lines.Select(l => l.Product.Id).ToArray(), Numbers = lines.Select(l => l.LotNumber!).ToArray(),
                Expiries = lines.Select(l => l.ExpiresOn).ToArray(),
            });

    private async Task<Dictionary<Guid, ReservationRow>> ReadReservationsAsync(string sql, object parameters)
    {
        var found = new Dictionary<Guid, ReservationRow>();
        await using var reader = await _connection.ExecuteReaderAsync(Command(sql, parameters));
        while (await reader.ReadAsync(cancellationToken))
        {
            var row = new ReservationRow(
                reader.GetGuid(0),
                new StockKey(reader.GetGuid(1), reader.GetGuid(2), await NullableGuidAsync(reader, 3), await NullableGuidAsync(reader, 4)),
                reader.GetDecimal(5),
                reader.GetString(6) == InventoryNames.Of(ReservationStatus.Active));
            found[row.Id] = row;
        }

        return found;
    }

    private async Task<Guid?> NullableGuidAsync(DbDataReader reader, int column) =>
        await reader.IsDBNullAsync(column, cancellationToken) ? null : reader.GetGuid(column);

    private DynamicParameters OnBalance(StockKey key, object? others)
    {
        var parameters = new DynamicParameters(others);
        parameters.AddDynamicParams(new
        {
            Tenant = tenantId, Now = now, User = userId, key.ProductId, key.WarehouseId, key.LocationId, key.LotId,
        });
        return parameters;
    }

    private Task<int> ExecuteAsync(string sql, object parameters) => _connection.ExecuteAsync(Command(sql, parameters));

    private CommandDefinition Command(string sql, object parameters) =>
        new(sql, parameters, transaction, cancellationToken: cancellationToken);
}
