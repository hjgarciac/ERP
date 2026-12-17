using Erp.SharedKernel.Results;
using Erp.SharedKernel.Domain;

namespace Erp.Modules.Inventory.Domain;

public enum PeriodStatus
{
    Closed = 1,

    /// <summary>Se cerró y alguien con permiso especial lo volvió a abrir.</summary>
    Reopened = 2,
}

/// <summary>
/// Mes de inventario de una empresa. Cerrado, no admite movimientos con fecha en él y su valoración queda congelada en una
/// instantánea. Se cierran en orden y solo se reabre el último; cada cambio queda en la auditoría.
/// </summary>
public sealed class InventoryPeriod : TenantOwnedEntity<Guid>
{
    public const int ReasonMaxLength = 500;

    private InventoryPeriod(Guid id)
        : base(id)
    {
    }

    public Guid CompanyId { get; private set; }

    /// <summary>Primer día del mes.</summary>
    public DateOnly StartsOn { get; private set; }

    /// <summary>Último día del mes.</summary>
    public DateOnly EndsOn { get; private set; }

    public PeriodStatus Status { get; private set; }

    public DateTimeOffset ClosedAt { get; private set; }

    public Guid ClosedBy { get; private set; }

    public DateTimeOffset? ReopenedAt { get; private set; }

    public Guid? ReopenedBy { get; private set; }

    public string? ReopenReason { get; private set; }

    /// <summary>Mes que contiene la fecha.</summary>
    public static (DateOnly Start, DateOnly End) MonthOf(DateOnly date)
    {
        var start = new DateOnly(date.Year, date.Month, 1);
        return (start, start.AddMonths(1).AddDays(-1));
    }

    /// <param name="month">Cualquier día del mes.</param>
    /// <param name="today">Hoy en la empresa: el mes debe haber terminado.</param>
    public static Result<InventoryPeriod> Close(Guid companyId, DateOnly month, DateOnly today, Guid userId, DateTimeOffset now)
    {
        var (start, end) = MonthOf(month);
        if (end >= today)
        {
            return Result.Failure<InventoryPeriod>(InventoryDocumentErrors.PeriodInvalid);
        }

        return Result.Success(new InventoryPeriod(Guid.CreateVersion7())
        {
            CompanyId = companyId, StartsOn = start, EndsOn = end, Status = PeriodStatus.Closed, ClosedAt = now, ClosedBy = userId,
        });
    }

    /// <summary>Vuelve a cerrar un periodo reabierto.</summary>
    public Result CloseAgain(Guid userId, DateTimeOffset now)
    {
        if (Status == PeriodStatus.Closed)
        {
            return Result.Failure(InventoryDocumentErrors.PeriodAlreadyClosed);
        }

        (Status, ClosedAt, ClosedBy) = (PeriodStatus.Closed, now, userId);
        return Result.Success();
    }

    public Result Reopen(Guid userId, DateTimeOffset now, string? reason)
    {
        if (Status != PeriodStatus.Closed)
        {
            return Result.Failure(InventoryDocumentErrors.PeriodNotFound);
        }

        if (reason?.Trim() is not { Length: > 0 and <= ReasonMaxLength } text)
        {
            return Result.Failure(InventoryDocumentErrors.ReopenReasonRequired);
        }

        (Status, ReopenedAt, ReopenedBy, ReopenReason) = (PeriodStatus.Reopened, now, userId, text);
        return Result.Success();
    }
}
