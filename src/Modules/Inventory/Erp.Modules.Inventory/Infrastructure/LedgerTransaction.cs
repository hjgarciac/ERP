using System.Data;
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

    /// <summary>
    /// Candado de los periodos de esas empresas: compartido para mover existencias, exclusivo para cerrar o reabrir. Lo primero
    /// que toma un documento, para que un cierre nunca espere a alguien que lo espera a él.
    /// </summary>
    /// <returns>Último día cerrado de cada empresa que tenga alguno.</returns>
    public async Task<Dictionary<Guid, DateOnly>> LockPeriodsAsync(IReadOnlyCollection<Guid> companyIds, bool exclusive)
    {
        var ids = companyIds.Distinct().Order().ToArray();
        await ExecuteAsync(
            $"""
            SELECT pg_advisory_xact_lock{(exclusive ? string.Empty : "_shared")}(
                       hashtextextended('inventory:' || @Tenant || ':period:' || id, 0))
              FROM unnest(@Ids) WITH ORDINALITY AS wanted(id, position) ORDER BY position
            """,
            new { Tenant = tenantId.ToString(), Ids = ids });
        var closed = await _connection.QueryRowsAsync(
            Command(
                """
                SELECT company_id, max(ends_on) FROM inventory.inventory_period
                 WHERE tenant_id = @Tenant AND company_id = ANY(@Ids) AND status = 'closed'
                 GROUP BY company_id
                """,
                new { Tenant = tenantId, Ids = ids }),
            r => (CompanyId: r.GetGuid(0), ClosedThrough: r.Date(1)));
        return closed.ToDictionary(c => c.CompanyId, c => c.ClosedThrough);
    }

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

    /// <summary>
    /// Cambia los saldos en ese orden, que es el que evita interbloqueos, en un solo viaje a la base: con uno por línea, los saldos de los
    /// productos más vendidos quedan bloqueados mientras van y vienen los demás.
    /// </summary>
    /// <returns>El primero que no alcanza; <c>null</c> si todos cambiaron. Si falla uno, quien llama revierte los demás.</returns>
    public async Task<BalanceChange?> ChangeBalancesAsync(IEnumerable<BalanceChange> changes)
    {
        var together = new List<BalanceChange>();
        foreach (var change in changes)
        {
            // PostgreSQL valida los CHECK de la fila de VALUES antes de ver el conflicto: lo que deja de venir en camino (negativo)
            // solo puede restarse de una fila que ya existe. Hay que saber si existe antes de insertar, así que va aparte.
            if (change.InTransit < 0 && !IsLimited(change))
            {
                if (await SendAsync(together) is { } failed)
                {
                    return failed;
                }

                together.Clear();
                if (await ExecuteAsync($"{UpdateBalanceSql} WHERE {BalanceKey}", OnBalance(change)) == 1)
                {
                    continue;
                }
            }

            together.Add(change);
        }

        return await SendAsync(together);
    }

    private const string UpdateBalanceSql =
        """
        UPDATE inventory.stock_balance
           SET on_hand = on_hand + @Delta, reserved = reserved - @FromReservation, in_transit = in_transit + @InTransit,
               updated_at = @Now, updated_by = @User
        """;

    // Sin reserva propia equivale a on_hand - reserved >= cantidad.
    private const string TakeBalanceSql = $"{UpdateBalanceSql} WHERE {BalanceKey} AND on_hand + @Delta >= reserved - @FromReservation";

    private const string UpsertBalanceSql =
        """
        INSERT INTO inventory.stock_balance AS b
               (tenant_id, id, product_id, warehouse_id, location_id, lot_id, on_hand, reserved, in_transit, created_at, created_by)
        VALUES (@Tenant, @Id, @ProductId, @WarehouseId, @LocationId, @LotId, @Delta, 0, @InTransit, @Now, @User)
        ON CONFLICT (tenant_id, product_id, warehouse_id, location_id, lot_id) DO UPDATE
           SET on_hand = b.on_hand + @Delta, reserved = b.reserved - @FromReservation, in_transit = b.in_transit + @InTransit,
               updated_at = @Now, updated_by = @User
        """;

    /// <summary>Sale mercancía y el saldo no puede quedar negativo.</summary>
    private static bool IsLimited(BalanceChange change) => change.Delta < 0 && !change.AllowNegative;

    private async Task<BalanceChange?> SendAsync(List<BalanceChange> changes)
    {
        if (changes.Count == 0)
        {
            return null;
        }

        await using var batch = _connection.CreateBatch();
        batch.Transaction = transaction;
        foreach (var change in changes)
        {
            var command = batch.CreateBatchCommand();
            command.CommandText = IsLimited(change) ? TakeBalanceSql : UpsertBalanceSql;
            Add(command, "Tenant", DbType.Guid, tenantId);
            Add(command, "Now", DbType.DateTimeOffset, now);
            Add(command, "User", DbType.Guid, userId);
            Add(command, "Id", DbType.Guid, Guid.CreateVersion7());
            Add(command, "ProductId", DbType.Guid, change.Key.ProductId);
            Add(command, "WarehouseId", DbType.Guid, change.Key.WarehouseId);
            Add(command, "LocationId", DbType.Guid, change.Key.LocationId);
            Add(command, "LotId", DbType.Guid, change.Key.LotId);
            Add(command, "Delta", DbType.Decimal, change.Delta);
            Add(command, "FromReservation", DbType.Decimal, change.FromReservation);
            Add(command, "InTransit", DbType.Decimal, change.InTransit);
            batch.BatchCommands.Add(command);
        }

        await batch.ExecuteNonQueryAsync(cancellationToken);
        return changes.Where((change, i) => IsLimited(change) && batch.BatchCommands[i].RecordsAffected != 1).FirstOrDefault();

        static void Add(DbBatchCommand command, string name, DbType type, object? value)
        {
            var parameter = command.CreateParameter();
            (parameter.ParameterName, parameter.DbType, parameter.Value) = (name, type, value ?? DBNull.Value);
            command.Parameters.Add(parameter);
        }
    }

    private DynamicParameters OnBalance(BalanceChange change) =>
        OnBalance(change.Key, new { change.Delta, change.FromReservation, change.InTransit });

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

    /// <summary>
    /// Registra los movimientos ya valorados. Los ids se piden antes a la secuencia para que la entrada de una transferencia
    /// apunte a su salida (<c>pair_id</c>); salen en orden, así que la salida va antes que su entrada.
    /// </summary>
    public async Task InsertMovementsAsync(
        StockSource source,
        IReadOnlyList<NewMovement> movements,
        IReadOnlyDictionary<NewMovement, CostedValue> costed,
        IReadOnlyDictionary<(Guid ProductId, string Number), Guid> serials)
    {
        // Una serie es una unidad base: su movimiento se registra en ella, no en la unidad del documento. El valor se reparte.
        var rows = movements.SelectMany(m =>
        {
            var cost = costed[m];
            if (m.Line.Serials.Count == 0)
            {
                return [new MovementRow(m, null, null, m.Quantity, m.Line.Unit, m.QtyBase, cost.Value, cost.UnitCost, cost)];
            }

            var each = CostRounding.Value(cost.Value / m.Line.Serials.Count);
            return m.Line.Serials.Select((number, i) => new MovementRow(
                m, serials[(m.Key.ProductId, number)], number, Math.Sign(m.QtyBase), m.Line.Product.BaseUnit, Math.Sign(m.QtyBase),
                i == m.Line.Serials.Count - 1 ? cost.Value - (each * (m.Line.Serials.Count - 1)) : each, cost.UnitCost, cost));
        }).ToList();

        var ids = (await _connection.QueryAsync<long>(Command(
            "SELECT nextval('inventory.stock_movement_id_seq') FROM generate_series(1, @Count)", new { rows.Count }))).Order().ToArray();
        var idOf = new Dictionary<(NewMovement, string?), long>();
        for (var i = 0; i < rows.Count; i++)
        {
            idOf[(rows[i].Movement, rows[i].Serial)] = ids[i];
        }

        await ExecuteAsync(
            """
            INSERT INTO inventory.stock_movement
                   (tenant_id, created_at, id, product_id, warehouse_id, location_id, lot_id, serial_id, kind, quantity, unit, qty_base,
                    unit_cost, value, company_id, cost_id, cost_basis, pair_id, source_type, source_id, source_line_id, posting_date,
                    rule_set_id, created_by)
            SELECT @Tenant, @Now, m.id, m.product_id, m.warehouse_id, m.location_id, m.lot_id, m.serial_id, m.kind, m.quantity, m.unit,
                   m.qty_base, m.unit_cost, m.value, m.company_id, m.cost_id, m.cost_basis, m.pair_id, @SourceType, @SourceId,
                   m.source_line_id, m.posting_date, m.rule_set_id, @User
              FROM unnest(@Ids, @Products, @Warehouses, @Locations, @Lots, @Serials, @Kinds, @Quantities, @Units, @QtyBases, @UnitCosts,
                          @Values, @Companies, @Costs, @Bases, @Pairs, @SourceLines, @PostingDates, @RuleSets) WITH ORDINALITY
                   AS m(id, product_id, warehouse_id, location_id, lot_id, serial_id, kind, quantity, unit, qty_base, unit_cost, value,
                        company_id, cost_id, cost_basis, pair_id, source_line_id, posting_date, rule_set_id, position)
             ORDER BY m.position
            """,
            new
            {
                Tenant = tenantId, Now = now, User = userId, SourceType = source.Type, SourceId = source.DocumentId, Ids = ids,
                Products = rows.Select(r => r.Movement.Key.ProductId).ToArray(),
                Warehouses = rows.Select(r => r.Movement.Key.WarehouseId).ToArray(),
                Locations = rows.Select(r => r.Movement.Key.LocationId).ToArray(),
                Lots = rows.Select(r => r.Movement.Key.LotId).ToArray(),
                Serials = rows.Select(r => r.SerialId).ToArray(),
                Kinds = rows.Select(r => InventoryNames.Of(r.Movement.Kind)).ToArray(),
                Quantities = rows.Select(r => r.Quantity).ToArray(), Units = rows.Select(r => r.Unit).ToArray(),
                QtyBases = rows.Select(r => r.QtyBase).ToArray(), UnitCosts = rows.Select(r => r.UnitCost).ToArray(),
                Values = rows.Select(r => r.Value).ToArray(),
                Companies = rows.Select(r => r.Movement.Scope.CompanyId).ToArray(),
                Costs = rows.Select(r => r.Cost.CostId).ToArray(),
                Bases = rows.Select(r => InventoryNames.CostBases.Of(r.Cost.Basis)).ToArray(),
                Pairs = rows.Select(r => r.Movement.Pair is { } pair ? idOf[(pair, r.Serial)] : (long?)null).ToArray(),
                SourceLines = rows.Select(r => r.Movement.Line.SourceLineId).ToArray(),
                PostingDates = rows.Select(r => r.Movement.Line.PostingDate).ToArray(),
                RuleSets = rows.Select(r => r.Movement.Line.RuleSetId).ToArray(),
            });
    }

    /// <summary>
    /// Bloquea las llaves de costo, creando las que falten, siempre en el orden de PostgreSQL: así lo hacen también el
    /// recálculo y los demás documentos. Va con los saldos ya bloqueados: un solo viaje a la base en el caso normal.
    /// </summary>
    /// <remarks>
    /// Quien crea una llave no puede tener bloqueada ninguna que ya existía: otro documento que las vea de otra forma las
    /// tomaría al revés. Por eso no se bloquea nada hasta que estén todas.
    /// </remarks>
    public async Task<Dictionary<CostKey, CostRow>> LockCostsAsync(IReadOnlyList<CostKey> keys)
    {
        CostKey[] distinct = [.. keys.Distinct()];
        var parameters = new
        {
            Tenant = tenantId, Now = now, User = userId, Count = distinct.Length,
            Ids = distinct.Select(_ => Guid.CreateVersion7()).ToArray(), Products = distinct.Select(k => k.ProductId).ToArray(),
            Companies = distinct.Select(k => k.CompanyId).ToArray(), Warehouses = distinct.Select(k => k.WarehouseId).ToArray(),
        };

        var found = await ReadCostsAsync(LockCostsSql, parameters);
        if (found.Count < distinct.Length)
        {
            await ExecuteAsync(InsertCostsSql, parameters);
            found = await ReadCostsAsync(LockCostsSql, parameters);
        }

        return found.ToDictionary(
            c => new CostKey(c.ProductId, c.CompanyId, c.WarehouseId),
            c => new CostRow(
                c.Id, new CostKey(c.ProductId, c.CompanyId, c.WarehouseId), new CostState(c.Quantity, c.Value, c.AverageCost, c.LastCost),
                c.LastPostingDate, c.RecostFrom));
    }

    private const string InsertCostsSql =
        """
        INSERT INTO inventory.product_cost
               (tenant_id, id, product_id, company_id, warehouse_id, quantity, value, average_cost, last_cost, created_at, created_by)
        SELECT @Tenant, k.id, k.product_id, k.company_id, k.warehouse_id, 0, 0, 0, 0, @Now, @User
          FROM unnest(@Ids, @Products, @Companies, @Warehouses) AS k(id, product_id, company_id, warehouse_id)
         ORDER BY k.product_id, k.company_id, k.warehouse_id NULLS FIRST
        ON CONFLICT (tenant_id, product_id, company_id, warehouse_id) DO NOTHING
        """;

    /// <summary>Todas o ninguna: si alguna no se ve todavía, no devuelve ni bloquea las demás.</summary>
    private const string LockCostsSql =
        """
        WITH visible AS (
            SELECT c.id
              FROM inventory.product_cost AS c
              JOIN unnest(@Products, @Companies, @Warehouses) AS k(product_id, company_id, warehouse_id)
                ON c.product_id = k.product_id AND c.company_id = k.company_id AND c.warehouse_id IS NOT DISTINCT FROM k.warehouse_id
             WHERE c.tenant_id = @Tenant)
        SELECT c.id, c.product_id, c.company_id, c.warehouse_id, c.quantity, c.value, c.average_cost, c.last_cost,
               c.last_posting_date, c.recost_from
          FROM inventory.product_cost AS c
         WHERE c.tenant_id = @Tenant AND c.id IN (SELECT v.id FROM visible AS v) AND (SELECT count(*) FROM visible) = @Count
         ORDER BY c.product_id, c.company_id, c.warehouse_id NULLS FIRST
           FOR UPDATE OF c
        """;

    private async Task<IReadOnlyList<CostRecord>> ReadCostsAsync(string sql, object parameters) =>
        await _connection.QueryRowsAsync(
            Command(sql, parameters),
            r => new CostRecord(
                r.GetGuid(0), r.GetGuid(1), r.GetGuid(2), r.NullableGuid(3), r.GetDecimal(4), r.GetDecimal(5), r.GetDecimal(6), r.GetDecimal(7),
                r.NullableDate(8), r.NullableDate(9)));

    public Task SaveCostsAsync(IEnumerable<CostRow> rows)
    {
        var all = rows.ToList();
        return ExecuteAsync(
            """
            UPDATE inventory.product_cost AS c
               SET quantity = r.quantity, value = r.value, average_cost = r.average_cost, last_cost = r.last_cost,
                   last_posting_date = r.last_posting_date, recost_from = r.recost_from, updated_at = @Now, updated_by = @User
              FROM unnest(@Ids, @Quantities, @Values, @Averages, @Lasts, @LastDates, @RecostFrom)
                   AS r(id, quantity, value, average_cost, last_cost, last_posting_date, recost_from)
             WHERE c.tenant_id = @Tenant AND c.id = r.id
            """,
            new
            {
                Tenant = tenantId, Now = now, User = userId, Ids = all.Select(r => r.Id).ToArray(),
                Quantities = all.Select(r => r.State.Quantity).ToArray(), Values = all.Select(r => r.State.Value).ToArray(),
                Averages = all.Select(r => r.State.AverageCost).ToArray(), Lasts = all.Select(r => r.State.LastCost).ToArray(),
                LastDates = all.Select(r => r.LastPostingDate).ToArray(), RecostFrom = all.Select(r => r.RecostFrom).ToArray(),
            });
    }

    /// <summary>Encola recálculos en la misma transacción: si el documento se revierte, no existen. Uno pendiente por llave.</summary>
    public Task RequestRecalculationsAsync(IEnumerable<RecalculationRequest> requests)
    {
        var all = requests.OrderBy(r => r.CostId).ToList();
        return all.Count == 0
            ? Task.CompletedTask
            : ExecuteAsync(
                """
                INSERT INTO inventory.cost_recalculation AS r
                       (tenant_id, id, cost_id, product_id, company_id, from_date, reason, status, attempts, created_at, created_by)
                SELECT @Tenant, n.id, n.cost_id, n.product_id, n.company_id, n.from_date, n.reason, 'pending', 0, @Now, @User
                  FROM unnest(@Ids, @Costs, @Products, @Companies, @Dates, @Reasons) WITH ORDINALITY
                       AS n(id, cost_id, product_id, company_id, from_date, reason, position)
                 ORDER BY n.position
                ON CONFLICT (tenant_id, cost_id) WHERE status = 'pending' DO UPDATE
                   SET from_date = least(r.from_date, EXCLUDED.from_date), updated_at = @Now, updated_by = @User
                """,
                new
                {
                    Tenant = tenantId, Now = now, User = userId, Ids = all.Select(_ => Guid.CreateVersion7()).ToArray(),
                    Costs = all.Select(r => r.CostId).ToArray(), Products = all.Select(r => r.Key.ProductId).ToArray(),
                    Companies = all.Select(r => r.Key.CompanyId).ToArray(), Dates = all.Select(r => r.FromDate).ToArray(),
                    Reasons = all.Select(r => r.Reason).ToArray(),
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

    private sealed record MovementRow(
        NewMovement Movement, Guid? SerialId, string? Serial, decimal Quantity, string Unit, decimal QtyBase, decimal Value, decimal UnitCost,
        CostedValue Cost);

    private sealed record CostRecord(
        Guid Id, Guid ProductId, Guid CompanyId, Guid? WarehouseId, decimal Quantity, decimal Value, decimal AverageCost, decimal LastCost,
        DateOnly? LastPostingDate, DateOnly? RecostFrom);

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
