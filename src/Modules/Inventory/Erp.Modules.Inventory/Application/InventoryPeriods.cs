using Erp.BuildingBlocks.Auditing;
using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Identity;
using Erp.Modules.Inventory.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Inventory.Application;

/// <summary>Códigos de la bitácora de seguridad del módulo (estables).</summary>
public static class InventorySecurityEvents
{
    public const string PeriodReopened = "inventory.period_reopened";
}

/// <summary>
/// Cierre mensual del inventario de una empresa. Cerrar espera a los documentos en curso, toma la instantánea de saldos y
/// costos (el kardex y el recálculo arrancan de ella) y desde entonces rechaza movimientos con fecha en el periodo. Solo se
/// reabre el último cerrado, con un permiso especial y un motivo que quedan auditados.
/// </summary>
internal sealed class InventoryPeriods(
    IInventoryDocuments documents,
    IPeriodClosing closing,
    IAccessControl access,
    ISecurityLog securityLog,
    ICurrentUser user,
    TimeProvider clock)
{
    public async Task<Result<IReadOnlyList<InventoryPeriod>>> ListAsync(Guid companyId, CancellationToken cancellationToken)
    {
        var allowed = await AuthorizeAsync(InventoryPermissions.PeriodClose, companyId, cancellationToken);
        return allowed.IsFailure
            ? Result.Failure<IReadOnlyList<InventoryPeriod>>(allowed.Error)
            : Result.Success(await documents.ListPeriodsAsync(companyId, cancellationToken));
    }

    /// <param name="month">Cualquier día del mes que se cierra.</param>
    public async Task<Result<InventoryPeriod>> CloseAsync(Guid companyId, DateOnly month, CancellationToken cancellationToken)
    {
        var allowed = await AuthorizeAsync(InventoryPermissions.PeriodClose, companyId, cancellationToken);
        if (allowed.IsFailure)
        {
            return Result.Failure<InventoryPeriod>(allowed.Error);
        }

        var today = Today();
        return await documents.ExecuteAsync(
            async (transaction, ct) =>
            {
                await closing.LockAsync(companyId, transaction, ct);
                var periods = await documents.ListPeriodsAsync(companyId, ct);
                var (start, end) = InventoryPeriod.MonthOf(month);
                var lastClosed = periods.FirstOrDefault(p => p.Status == PeriodStatus.Closed);
                var existing = periods.FirstOrDefault(p => p.StartsOn == start);
                if (existing?.Status == PeriodStatus.Closed)
                {
                    return Result.Failure<InventoryPeriod>(InventoryDocumentErrors.PeriodAlreadyClosed);
                }

                // En orden: el siguiente al último cerrado (el primero puede ser cualquier mes ya terminado).
                if (lastClosed is not null && start != lastClosed.EndsOn.AddDays(1))
                {
                    return Result.Failure<InventoryPeriod>(
                        InventoryDocumentErrors.PeriodOutOfOrder.With("expected", lastClosed.EndsOn.AddDays(1)));
                }

                if (await closing.CountPendingRecalculationsAsync(companyId, end, transaction, ct) > 0)
                {
                    return Result.Failure<InventoryPeriod>(InventoryDocumentErrors.RecalculationPending);
                }

                if (await closing.CountPendingAdjustmentsAsync(companyId, start, end, transaction, ct) > 0)
                {
                    return Result.Failure<InventoryPeriod>(InventoryDocumentErrors.DocumentsOpen);
                }

                InventoryPeriod period;
                if (existing is not null)
                {
                    var closed = existing.CloseAgain(user.UserId, clock.GetUtcNow());
                    if (closed.IsFailure)
                    {
                        return Result.Failure<InventoryPeriod>(closed.Error);
                    }

                    period = existing;
                }
                else
                {
                    var created = InventoryPeriod.Close(companyId, month, today, user.UserId, clock.GetUtcNow());
                    if (created.IsFailure)
                    {
                        return created;
                    }

                    period = created.Value;
                    documents.Add(period);
                }

                await closing.TakeSnapshotsAsync(period, lastClosed?.EndsOn, transaction, ct);
                return Result.Success(period);
            },
            cancellationToken);
    }

    /// <summary>Solo el último cerrado. Borra su instantánea: al volver a cerrarlo se toma otra.</summary>
    public async Task<Result<InventoryPeriod>> ReopenAsync(
        Guid companyId, DateOnly month, string? reason, uint? rowVersion, CancellationToken cancellationToken)
    {
        var allowed = await AuthorizeAsync(InventoryPermissions.PeriodReopen, companyId, cancellationToken);
        if (allowed.IsFailure)
        {
            return Result.Failure<InventoryPeriod>(allowed.Error);
        }

        var reopened = await documents.ExecuteAsync(
            async (transaction, ct) =>
            {
                await closing.LockAsync(companyId, transaction, ct);
                var periods = await documents.ListPeriodsAsync(companyId, ct);
                var (start, _) = InventoryPeriod.MonthOf(month);
                if (periods.FirstOrDefault(p => p.StartsOn == start && p.Status == PeriodStatus.Closed) is not { } period)
                {
                    return Result.Failure<InventoryPeriod>(InventoryDocumentErrors.PeriodNotFound);
                }

                if (periods.First(p => p.Status == PeriodStatus.Closed).Id != period.Id)
                {
                    return Result.Failure<InventoryPeriod>(InventoryDocumentErrors.PeriodNotLastClosed);
                }

                if (rowVersion is { } version)
                {
                    documents.ExpectRowVersion(period, version);
                }

                var done = period.Reopen(user.UserId, clock.GetUtcNow(), reason);
                if (done.IsFailure)
                {
                    return Result.Failure<InventoryPeriod>(done.Error);
                }

                await closing.DeleteSnapshotsAsync(companyId, period.EndsOn, transaction, ct);
                return Result.Success(period);
            },
            cancellationToken);
        if (reopened.IsSuccess)
        {
            await securityLog.WriteAsync(new SecurityEvent(
                InventorySecurityEvents.PeriodReopened,
                SecurityOutcome.Succeeded,
                user.UserId,
                new Dictionary<string, string?>
                {
                    ["companyId"] = companyId.ToString(),
                    ["startsOn"] = reopened.Value.StartsOn.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                    ["reason"] = reopened.Value.ReopenReason,
                }));
        }

        return reopened;
    }

    private Task<Result> AuthorizeAsync(string permission, Guid companyId, CancellationToken cancellationToken) =>
        access.AuthorizeAsync(permission, new DataScopeRef(DataScopeKind.Company, companyId), cancellationToken);

    /// <summary>
    /// El día más atrasado del mundo (UTC-12): el mes debe haber terminado en todas las sucursales de la empresa, estén en la zona
    /// que estén.
    /// </summary>
    private DateOnly Today() => DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime.AddHours(-12));
}
