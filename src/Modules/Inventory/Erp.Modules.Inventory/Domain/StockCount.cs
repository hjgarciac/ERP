using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Inventory.Domain;

public enum CountStatus
{
    /// <summary>Las cantidades teóricas están congeladas y se está contando.</summary>
    Counting = 1,

    /// <summary>Se calcularon las diferencias; aún no mueven nada.</summary>
    Reconciled = 2,

    /// <summary>Generó su ajuste.</summary>
    Adjusted = 3,

    Cancelled = 4,
}

/// <summary>
/// Hoja de conteo físico de un almacén, opcionalmente de una ubicación o una categoría. Al crearla se congela lo que el sistema
/// dice que hay; la diferencia con lo contado se aplica después a lo que haya entonces, así que se puede seguir vendiendo
/// mientras se cuenta.
/// </summary>
public sealed class StockCount : TenantOwnedEntity<Guid>
{
    private readonly List<StockCountLine> _lines = [];

    private StockCount(Guid id)
        : base(id)
    {
    }

    public Guid CompanyId { get; private set; }

    public Guid WarehouseId { get; private set; }

    /// <summary>Solo esa ubicación; <c>null</c> = todo el almacén.</summary>
    public Guid? LocationId { get; private set; }

    /// <summary>Solo los productos de esa categoría.</summary>
    public Guid? CategoryId { get; private set; }

    public CountStatus Status { get; private set; }

    /// <summary>Fecha contable del ajuste que genere.</summary>
    public DateOnly CountDate { get; private set; }

    /// <summary>Momento en que se congelaron las cantidades teóricas.</summary>
    public DateTimeOffset FrozenAt { get; private set; }

    public string? Notes { get; private set; }

    public Guid? AdjustmentId { get; private set; }

    public IReadOnlyList<StockCountLine> Lines => _lines;

    public static Result<StockCount> Create(
        Guid companyId, Guid warehouseId, Guid? locationId, Guid? categoryId, DateOnly countDate, DateTimeOffset frozenAt, string? notes,
        IEnumerable<(Guid ProductId, Guid? LocationId, Guid? LotId, decimal Theoretical)> frozen)
    {
        notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        if (notes is { Length: > StockAdjustment.NotesMaxLength })
        {
            return Result.Failure<StockCount>(InventoryDocumentErrors.NotesTooLong);
        }

        var count = new StockCount(Guid.CreateVersion7())
        {
            CompanyId = companyId, WarehouseId = warehouseId, LocationId = locationId, CategoryId = categoryId, Status = CountStatus.Counting,
            CountDate = countDate, FrozenAt = frozenAt, Notes = notes,
        };
        count._lines.AddRange(frozen.Select(f => new StockCountLine(count.Id, f.ProductId, f.LocationId, f.LotId, f.Theoretical)));
        return count._lines.Count == 0 ? Result.Failure<StockCount>(InventoryDocumentErrors.CountEmpty) : Result.Success(count);
    }

    /// <summary>Calcula la diferencia de cada línea contada.</summary>
    /// <param name="uncountedAsZero">Lo que nadie contó no está: su diferencia es todo lo teórico.</param>
    public Result Reconcile(bool uncountedAsZero)
    {
        if (Status != CountStatus.Counting)
        {
            return Result.Failure(InventoryDocumentErrors.CountStatusInvalid.With("status", Status.ToString()));
        }

        foreach (var line in _lines)
        {
            line.Difference = (line.Counted ?? (uncountedAsZero ? 0 : line.Theoretical)) - line.Theoretical;
        }

        Status = CountStatus.Reconciled;
        return Result.Success();
    }

    /// <param name="adjustmentId"><c>null</c> si no hubo diferencias.</param>
    public Result MarkAdjusted(Guid? adjustmentId)
    {
        if (Status != CountStatus.Reconciled)
        {
            return Result.Failure(InventoryDocumentErrors.CountStatusInvalid.With("status", Status.ToString()));
        }

        (Status, AdjustmentId) = (CountStatus.Adjusted, adjustmentId);
        return Result.Success();
    }

    /// <summary>Su ajuste se rechazó: vuelve a estar conciliado para corregirlo o generarlo otra vez.</summary>
    public void AdjustmentRejected()
    {
        if (Status == CountStatus.Adjusted)
        {
            (Status, AdjustmentId) = (CountStatus.Reconciled, null);
        }
    }

    /// <summary>Volver a contar: borra las diferencias pero no lo contado.</summary>
    public Result Reopen()
    {
        if (Status != CountStatus.Reconciled)
        {
            return Result.Failure(InventoryDocumentErrors.CountStatusInvalid.With("status", Status.ToString()));
        }

        foreach (var line in _lines)
        {
            line.Difference = null;
        }

        Status = CountStatus.Counting;
        return Result.Success();
    }

    public Result Cancel()
    {
        if (Status is not (CountStatus.Counting or CountStatus.Reconciled))
        {
            return Result.Failure(InventoryDocumentErrors.CountStatusInvalid.With("status", Status.ToString()));
        }

        Status = CountStatus.Cancelled;
        return Result.Success();
    }
}

/// <summary>Lo que se cuenta en una ubicación y un lote. Lo contado lo suma el SQL de captura, para no perder conteos simultáneos.</summary>
public sealed class StockCountLine : TenantOwnedEntity<Guid>
{
    private StockCountLine(Guid id)
        : base(id)
    {
    }

    internal StockCountLine(Guid countId, Guid productId, Guid? locationId, Guid? lotId, decimal theoretical)
        : base(Guid.CreateVersion7())
    {
        (CountId, ProductId, LocationId, LotId, Theoretical) = (countId, productId, locationId, lotId, theoretical);
    }

    public Guid CountId { get; private set; }

    public Guid ProductId { get; private set; }

    public Guid? LocationId { get; private set; }

    public Guid? LotId { get; private set; }

    /// <summary>Lo que había según el sistema al congelar, en la unidad base.</summary>
    public decimal Theoretical { get; private set; }

    /// <summary><c>null</c> mientras nadie lo cuente.</summary>
    public decimal? Counted { get; private set; }

    public DateTimeOffset? CountedAt { get; private set; }

    public Guid? CountedBy { get; private set; }

    /// <summary>Contado menos teórico, al conciliar.</summary>
    public decimal? Difference { get; internal set; }
}
