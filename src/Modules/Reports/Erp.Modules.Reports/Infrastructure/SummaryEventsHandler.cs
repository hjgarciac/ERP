using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Inventory.Contracts;
using Erp.Modules.Sales.Contracts;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Erp.Modules.Reports.Infrastructure;

/// <summary>Días que hay que volver a sumar. Es público porque lo piden los handlers de mensajes.</summary>
public interface IPendingDays
{
    Task AddAsync(SalesDay day, CancellationToken cancellationToken);

    Task AddAsync(IReadOnlyList<StockDay> days, CancellationToken cancellationToken);
}

/// <summary>
/// Handlers del worker: solo anotan qué día cambió. Sumarlo aquí repetiría el día entero con cada venta; lo hace
/// <see cref="SummaryRefresher"/>, una vez por pasada. Piden el DbContext para compartir la transacción del mensaje.
/// </summary>
#pragma warning disable CA1062 // Wolverine nunca pasa nulos.
#pragma warning disable IDE0060 // El DbContext está en la firma para Wolverine.
public static class SummaryEventsHandler
{
    public static Task Handle(SalesDayChanged message, ReportsDbContext db, IPendingDays queue, CancellationToken cancellationToken) =>
        queue.AddAsync(message.Day, cancellationToken);

    public static Task Handle(StockDaysChanged message, ReportsDbContext db, IPendingDays queue, CancellationToken cancellationToken) =>
        queue.AddAsync(message.Days, cancellationToken);
}
#pragma warning restore IDE0060, CA1062

internal sealed class PendingDays(ReportsDbContext db, ITenantContext tenant, TimeProvider clock) : IPendingDays
{
    public Task AddAsync(SalesDay day, CancellationToken cancellationToken) =>
        AddAsync(Domain.SummaryKind.Sales, [day.CompanyId], [day.BranchId], [day.Day], cancellationToken);

    public Task AddAsync(IReadOnlyList<StockDay> days, CancellationToken cancellationToken) => AddAsync(
        Domain.SummaryKind.Stock, [.. days.Select(d => d.CompanyId)], [.. days.Select(d => d.WarehouseId)], [.. days.Select(d => d.Day)],
        cancellationToken);

    private async Task AddAsync(Domain.SummaryKind kind, Guid[] companies, Guid[] places, DateOnly[] days, CancellationToken cancellationToken)
    {
        // Ordenadas: dos mensajes con los mismos días toman las filas en el mismo orden y no se bloquean entre sí.
        await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO reports.pending_day (tenant_id, kind, company_id, place_id, day, version, requested_at, created_at, created_by)
            SELECT DISTINCT @tenant, @kind, d.company_id, d.place_id, d.day, 1, @now, @now, @user
              FROM unnest(@companies, @places, @days) AS d (company_id, place_id, day)
             ORDER BY d.company_id, d.place_id, d.day
            ON CONFLICT (tenant_id, kind, company_id, place_id, day) DO UPDATE SET version = pending_day.version + 1, updated_at = @now
            """,
            [
                new NpgsqlParameter("tenant", tenant.TenantId!.Value), new NpgsqlParameter("kind", (short)kind),
                new NpgsqlParameter("now", clock.GetUtcNow()), new NpgsqlParameter("user", SystemUser.Id),
                new NpgsqlParameter("companies", companies), new NpgsqlParameter("places", places), new NpgsqlParameter("days", days),
            ],
            cancellationToken);
    }
}
