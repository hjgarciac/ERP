using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Inventory.Domain;

/// <summary>Motivo de un ajuste. Su clave se guarda y se traduce en la pantalla.</summary>
public enum AdjustmentReason
{
    /// <summary>Resultado de un conteo físico.</summary>
    PhysicalCount = 1,

    Damage = 2,

    Loss = 3,

    Expiry = 4,

    /// <summary>Corrige un error de registro.</summary>
    Correction = 5,

    /// <summary>Faltante o sobrante al cerrar una transferencia en tránsito.</summary>
    TransferDifference = 6,

    Other = 7,
}

public enum AdjustmentStatus
{
    /// <summary>Espera a que alguien con permiso lo apruebe. Aún no mueve nada.</summary>
    PendingApproval = 1,

    /// <summary>Movió las existencias. Ya no cambia: se corrige con otro ajuste.</summary>
    Posted = 2,

    Rejected = 3,
}

/// <summary>
/// Corrección de existencias en un almacén, con motivo. Si la empresa lo exige, un aprobador lo revisa antes de mover nada
/// (un solo nivel). Registrado, es inmutable.
/// </summary>
public sealed class StockAdjustment : TenantOwnedEntity<Guid>
{
    public const int NotesMaxLength = 500;

    private readonly List<StockAdjustmentLine> _lines = [];

    private StockAdjustment(Guid id)
        : base(id)
    {
    }

    public Guid CompanyId { get; private set; }

    public Guid WarehouseId { get; private set; }

    public AdjustmentReason Reason { get; private set; }

    public string? Notes { get; private set; }

    public AdjustmentStatus Status { get; private set; }

    /// <summary>Fecha contable de los movimientos.</summary>
    public DateOnly PostingDate { get; private set; }

    /// <summary>Documento que lo originó (<c>inventory.count</c>, <c>inventory.transfer</c>), si alguno.</summary>
    public string? SourceType { get; private set; }

    public Guid? SourceId { get; private set; }

    public Guid RequestedBy { get; private set; }

    public Guid? ReviewedBy { get; private set; }

    public DateTimeOffset? ReviewedAt { get; private set; }

    public string? RejectionReason { get; private set; }

    /// <summary>Valor neto registrado, al costo promedio de cada línea; <c>null</c> hasta registrarlo.</summary>
    public decimal? PostedValue { get; private set; }

    public IReadOnlyList<StockAdjustmentLine> Lines => _lines;

    /// <param name="lines">Ya validadas contra el catálogo. La cantidad lleva signo: positiva entra, negativa sale.</param>
    public static Result<StockAdjustment> Create(
        Guid companyId, Guid warehouseId, AdjustmentReason reason, string? notes, DateOnly postingDate, Guid requestedBy,
        IReadOnlyList<AdjustmentLineData> lines, (string Type, Guid Id)? source = null)
    {
        notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        if (notes is { Length: > NotesMaxLength })
        {
            return Result.Failure<StockAdjustment>(InventoryDocumentErrors.NotesTooLong);
        }

        if (!Enum.IsDefined(reason))
        {
            return Result.Failure<StockAdjustment>(InventoryDocumentErrors.AdjustmentReasonInvalid);
        }

        if (lines.Count == 0 || lines.Any(l => l.Quantity == 0 || (l.Quantity < 0 && l.UnitCost is not null) || l.UnitCost < 0))
        {
            return Result.Failure<StockAdjustment>(InventoryDocumentErrors.AdjustmentLineInvalid);
        }

        var adjustment = new StockAdjustment(Guid.CreateVersion7())
        {
            CompanyId = companyId, WarehouseId = warehouseId, Reason = reason, Notes = notes, Status = AdjustmentStatus.PendingApproval,
            PostingDate = postingDate, RequestedBy = requestedBy, SourceType = source?.Type, SourceId = source?.Id,
        };
        adjustment._lines.AddRange(lines.Select((l, i) => new StockAdjustmentLine(adjustment.Id, i + 1, l)));
        return Result.Success(adjustment);
    }

    /// <param name="values">Valor de cada línea, con signo, en el orden de <see cref="Lines"/>.</param>
    public void MarkPosted(IReadOnlyList<decimal> values, Guid? approvedBy, DateTimeOffset now)
    {
        if (Status != AdjustmentStatus.PendingApproval)
        {
            throw new DomainException(InventoryDocumentErrors.AdjustmentNotPending);
        }

        for (var i = 0; i < _lines.Count; i++)
        {
            _lines[i].Value = values[i];
        }

        (Status, PostedValue, ReviewedBy, ReviewedAt) = (AdjustmentStatus.Posted, values.Sum(), approvedBy, approvedBy is null ? null : now);
    }

    public Result Reject(Guid userId, DateTimeOffset now, string? reason)
    {
        if (Status != AdjustmentStatus.PendingApproval)
        {
            return Result.Failure(InventoryDocumentErrors.AdjustmentNotPending);
        }

        if (reason?.Trim() is not { Length: > 0 and <= NotesMaxLength } text)
        {
            return Result.Failure(InventoryDocumentErrors.RejectionReasonRequired);
        }

        (Status, ReviewedBy, ReviewedAt, RejectionReason) = (AdjustmentStatus.Rejected, userId, now, text);
        return Result.Success();
    }
}

/// <param name="Quantity">Con signo, en <paramref name="Unit"/>.</param>
/// <param name="UnitCost">Solo en entradas: por unidad base. Sin él, entra al promedio vigente.</param>
public sealed record AdjustmentLineData(
    Guid ProductId, Guid? LocationId, string? LotNumber, DateOnly? ExpiresOn, decimal Quantity, string Unit, decimal? UnitCost)
{
    /// <summary>Solo las del cierre de una transferencia: destino al que iba lo que falta.</summary>
    public Guid? InTransitToLocationId { get; init; }

    public Guid? InTransitToWarehouseId { get; init; }

    /// <summary>Línea de la transferencia o del conteo que la originó.</summary>
    public Guid? SourceLineId { get; init; }
}

public sealed class StockAdjustmentLine : TenantOwnedEntity<Guid>
{
    private StockAdjustmentLine(Guid id)
        : base(id)
    {
    }

    internal StockAdjustmentLine(Guid adjustmentId, int lineNo, AdjustmentLineData data)
        : base(Guid.CreateVersion7())
    {
        AdjustmentId = adjustmentId;
        LineNo = lineNo;
        (ProductId, LocationId, LotNumber, ExpiresOn, Quantity, Unit, UnitCost) =
            (data.ProductId, data.LocationId, data.LotNumber, data.ExpiresOn, data.Quantity, data.Unit, data.UnitCost);
        (InTransitToWarehouseId, InTransitToLocationId, SourceLineId) = (data.InTransitToWarehouseId, data.InTransitToLocationId, data.SourceLineId);
    }

    public Guid AdjustmentId { get; private set; }

    public int LineNo { get; private set; }

    public Guid ProductId { get; private set; }

    public Guid? LocationId { get; private set; }

    public string? LotNumber { get; private set; }

    public DateOnly? ExpiresOn { get; private set; }

    /// <summary>Con signo: positiva entra, negativa sale.</summary>
    public decimal Quantity { get; private set; }

    public string Unit { get; private set; } = string.Empty;

    public decimal? UnitCost { get; private set; }

    /// <summary>Con signo, al registrarlo.</summary>
    public decimal? Value { get; internal set; }

    public Guid? InTransitToWarehouseId { get; private set; }

    public Guid? InTransitToLocationId { get; private set; }

    public Guid? SourceLineId { get; private set; }

    public AdjustmentLineData ToData() => new(ProductId, LocationId, LotNumber, ExpiresOn, Quantity, Unit, UnitCost)
    {
        InTransitToWarehouseId = InTransitToWarehouseId, InTransitToLocationId = InTransitToLocationId, SourceLineId = SourceLineId,
    };
}
