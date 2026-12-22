using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Inventory.Domain;

public enum TransferStatus
{
    /// <summary>Despachada: todo está en el almacén de tránsito.</summary>
    InTransit = 1,

    PartiallyReceived = 2,

    /// <summary>Llegó todo.</summary>
    Received = 3,

    /// <summary>Lo que no llegó espera a que se apruebe su ajuste.</summary>
    Closing = 4,

    /// <summary>Se cerró con faltante.</summary>
    Closed = 5,
}

/// <summary>
/// Transferencia en dos pasos: el despacho saca del origen y deja en el almacén de tránsito, al mismo costo; cada recepción
/// pasa del tránsito al destino. Lo que nunca llega se cierra con un ajuste aprobado. Cada paso se registra en su fecha.
/// </summary>
public sealed class StockTransfer : TenantOwnedEntity<Guid>
{
    private readonly List<StockTransferLine> _lines = [];
    private readonly List<StockTransferReceipt> _receipts = [];

    private StockTransfer(Guid id)
        : base(id)
    {
    }

    public Guid CompanyId { get; private set; }

    public Guid OriginWarehouseId { get; private set; }

    public Guid TransitWarehouseId { get; private set; }

    public Guid DestinationWarehouseId { get; private set; }

    public TransferStatus Status { get; private set; }

    public DateOnly DispatchDate { get; private set; }

    public string? Notes { get; private set; }

    /// <summary>Ajuste que cierra el faltante, mientras se aprueba y después.</summary>
    public Guid? ClosingAdjustmentId { get; private set; }

    public IReadOnlyList<StockTransferLine> Lines => _lines;

    public IReadOnlyList<StockTransferReceipt> Receipts => _receipts;

    public static Result<StockTransfer> Dispatch(
        Guid companyId, Guid origin, Guid transit, Guid destination, DateOnly dispatchDate, string? notes, IReadOnlyList<TransferLineData> lines)
    {
        notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        if (notes is { Length: > StockAdjustment.NotesMaxLength })
        {
            return Result.Failure<StockTransfer>(InventoryDocumentErrors.NotesTooLong);
        }

        if (origin == destination)
        {
            return Result.Failure<StockTransfer>(InventoryDocumentErrors.TransferSameWarehouse);
        }

        var transfer = new StockTransfer(Guid.CreateVersion7())
        {
            CompanyId = companyId, OriginWarehouseId = origin, TransitWarehouseId = transit, DestinationWarehouseId = destination,
            Status = TransferStatus.InTransit, DispatchDate = dispatchDate, Notes = notes,
        };
        transfer._lines.AddRange(lines.Select((l, i) => new StockTransferLine(transfer.Id, i + 1, l)));
        return Result.Success(transfer);
    }

    /// <summary>Valida y anota una recepción.</summary>
    /// <param name="quantities">Por línea, en la unidad base; las que no vienen no se reciben.</param>
    public Result<StockTransferReceipt> Receive(IReadOnlyDictionary<Guid, decimal> quantities, DateOnly postingDate)
    {
        if (Status is not (TransferStatus.InTransit or TransferStatus.PartiallyReceived))
        {
            return Result.Failure<StockTransferReceipt>(InventoryDocumentErrors.TransferStatusInvalid.With("status", Status.ToString()));
        }

        foreach (var (lineId, quantity) in quantities)
        {
            if (_lines.Find(l => l.Id == lineId) is not { } line)
            {
                return Result.Failure<StockTransferReceipt>(InventoryDocumentErrors.TransferLineNotFound);
            }

            if (quantity <= 0 || quantity > line.Pending)
            {
                return Result.Failure<StockTransferReceipt>(
                    InventoryDocumentErrors.TransferOverReceipt.With("line", line.LineNo).With("pending", line.Pending));
            }
        }

        if (quantities.Count == 0)
        {
            return Result.Failure<StockTransferReceipt>(InventoryDocumentErrors.TransferLineNotFound);
        }

        var receipt = new StockTransferReceipt(Id, postingDate, quantities);
        foreach (var (lineId, quantity) in quantities)
        {
            _lines.Single(l => l.Id == lineId).ReceivedQty += quantity;
        }

        _receipts.Add(receipt);
        Status = _lines.All(l => l.Pending == 0) ? TransferStatus.Received : TransferStatus.PartiallyReceived;
        return Result.Success(receipt);
    }

    /// <summary>El faltante pasa a un ajuste que espera aprobación.</summary>
    public Result StartClosing(Guid adjustmentId)
    {
        if (Status is not (TransferStatus.InTransit or TransferStatus.PartiallyReceived))
        {
            return Result.Failure(InventoryDocumentErrors.TransferStatusInvalid.With("status", Status.ToString()));
        }

        (Status, ClosingAdjustmentId) = (TransferStatus.Closing, adjustmentId);
        return Result.Success();
    }

    /// <summary>Se aprobó el ajuste: lo que faltaba queda como faltante.</summary>
    public void Close()
    {
        if (Status != TransferStatus.Closing)
        {
            throw new DomainException(InventoryDocumentErrors.TransferStatusInvalid.With("status", Status.ToString()));
        }

        foreach (var line in _lines)
        {
            line.ShortageQty += line.Pending;
        }

        Status = TransferStatus.Closed;
    }

    /// <summary>Se rechazó el ajuste: sigue esperando mercancía.</summary>
    public void ClosingRejected()
    {
        if (Status == TransferStatus.Closing)
        {
            Status = _lines.Any(l => l.ReceivedQty > 0) ? TransferStatus.PartiallyReceived : TransferStatus.InTransit;
            ClosingAdjustmentId = null;
        }
    }
}

/// <param name="Quantity">En <paramref name="Unit"/>.</param>
/// <param name="QtyBase">La misma, en la unidad base.</param>
public sealed record TransferLineData(
    Guid ProductId, Guid? FromLocationId, Guid? ToLocationId, string? LotNumber, decimal Quantity, string Unit, decimal QtyBase);

public sealed class StockTransferLine : TenantOwnedEntity<Guid>
{
    private StockTransferLine(Guid id)
        : base(id)
    {
    }

    internal StockTransferLine(Guid transferId, int lineNo, TransferLineData data)
        : base(Guid.CreateVersion7())
    {
        (TransferId, LineNo) = (transferId, lineNo);
        (ProductId, FromLocationId, ToLocationId, LotNumber, Quantity, Unit, QtyBase) =
            (data.ProductId, data.FromLocationId, data.ToLocationId, data.LotNumber, data.Quantity, data.Unit, data.QtyBase);
    }

    public Guid TransferId { get; private set; }

    public int LineNo { get; private set; }

    public Guid ProductId { get; private set; }

    public Guid? FromLocationId { get; private set; }

    public Guid? ToLocationId { get; private set; }

    public string? LotNumber { get; private set; }

    public decimal Quantity { get; private set; }

    public string Unit { get; private set; } = string.Empty;

    public decimal QtyBase { get; private set; }

    /// <summary>Valor con que salió del origen; el tránsito lo conserva.</summary>
    public decimal DispatchValue { get; internal set; }

    /// <summary>Por unidad base.</summary>
    public decimal UnitCost { get; internal set; }

    public decimal ReceivedQty { get; internal set; }

    /// <summary>Lo que se dio por perdido al cerrar.</summary>
    public decimal ShortageQty { get; internal set; }

    /// <summary>Lo que falta por llegar, en la unidad base.</summary>
    public decimal Pending => QtyBase - ReceivedQty - ShortageQty;
}

/// <summary>Una llegada al destino, con su fecha contable.</summary>
public sealed class StockTransferReceipt : TenantOwnedEntity<Guid>
{
    private readonly List<StockTransferReceiptLine> _lines = [];

    private StockTransferReceipt(Guid id)
        : base(id)
    {
    }

    internal StockTransferReceipt(Guid transferId, DateOnly postingDate, IReadOnlyDictionary<Guid, decimal> quantities)
        : base(Guid.CreateVersion7())
    {
        (TransferId, PostingDate) = (transferId, postingDate);
        _lines.AddRange(quantities.Select(q => new StockTransferReceiptLine(Id, q.Key, q.Value)));
    }

    public Guid TransferId { get; private set; }

    public DateOnly PostingDate { get; private set; }

    public IReadOnlyList<StockTransferReceiptLine> Lines => _lines;
}

public sealed class StockTransferReceiptLine : TenantOwnedEntity<Guid>
{
    private StockTransferReceiptLine(Guid id)
        : base(id)
    {
    }

    internal StockTransferReceiptLine(Guid receiptId, Guid transferLineId, decimal quantity)
        : base(Guid.CreateVersion7())
    {
        (ReceiptId, TransferLineId, QtyBase) = (receiptId, transferLineId, quantity);
    }

    public Guid ReceiptId { get; private set; }

    public Guid TransferLineId { get; private set; }

    public decimal QtyBase { get; private set; }
}
