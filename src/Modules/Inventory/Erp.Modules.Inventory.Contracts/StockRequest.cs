namespace Erp.Modules.Inventory.Contracts;

public enum StockOperation
{
    Receive = 1,
    Issue = 2,
    Transfer = 3,
    Reserve = 4,
}

/// <summary>Documento que mueve o aparta existencias.</summary>
/// <param name="Type"><c>modulo.documento</c>, p. ej. <c>sales.invoice</c>; máximo 60 caracteres.</param>
public sealed record StockSource(string Type, Guid DocumentId);

/// <summary>Dónde están las existencias.</summary>
/// <param name="LocationId"><c>null</c> = directamente en el almacén.</param>
public sealed record StockPlace(Guid WarehouseId, Guid? LocationId = null);

/// <summary>Línea de un documento.</summary>
/// <param name="ProductId">Producto o variante que lleve existencias.</param>
/// <param name="Place">De dónde sale o a dónde entra.</param>
/// <param name="Quantity">Siempre positiva, en <paramref name="Unit"/>.</param>
/// <param name="Unit">Una de las del producto.</param>
public sealed record StockLine(Guid ProductId, StockPlace Place, decimal Quantity, string Unit)
{
    /// <summary>Obligatorio si el producto lleva lotes.</summary>
    public string? LotNumber { get; init; }

    /// <summary>Solo en entradas. Obligatorio si el producto controla vencimiento y el lote es nuevo.</summary>
    public DateOnly? ExpiresOn { get; init; }

    /// <summary>Una por cada unidad base si el producto lleva series. Al reservar no se indican: se eligen al despachar.</summary>
    public IReadOnlyList<string> Serials { get; init; } = [];

    /// <summary>
    /// Solo en entradas, y obligatorio en ellas salvo en los ajustes: por unidad BASE, en la moneda de la empresa. Un ajuste
    /// sin costo entra al costo promedio vigente. Una devolución de venta debe traer el costo con que salió.
    /// </summary>
    public decimal? UnitCost { get; init; }

    /// <summary>Solo en salidas y transferencias: lo que cubra la reserva se descuenta de ella; el resto, de lo disponible.</summary>
    public Guid? ReservationId { get; init; }

    /// <summary>Solo en transferencias.</summary>
    public StockPlace? To { get; init; }

    /// <summary>Línea del documento, para seguirle el rastro.</summary>
    public Guid? SourceLineId { get; init; }
}

/// <summary>Lo que se pide hacer con las existencias.</summary>
public sealed class StockRequest
{
    private static readonly MovementKind[] ReceiptKinds =
        [MovementKind.OpeningBalance, MovementKind.PurchaseReceipt, MovementKind.SaleReturn, MovementKind.Adjustment];

    private static readonly MovementKind[] IssueKinds = [MovementKind.Sale, MovementKind.PurchaseReturn, MovementKind.Adjustment];

    private StockRequest(StockOperation operation, StockSource source, IReadOnlyList<StockLine> lines)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(source.Type);
        ArgumentNullException.ThrowIfNull(lines);
        if (lines.Count == 0)
        {
            throw new ArgumentException("Indique al menos una línea.", nameof(lines));
        }

        (Operation, Source, Lines) = (operation, source, lines);
    }

    public StockOperation Operation { get; }

    public StockSource Source { get; }

    public IReadOnlyList<StockLine> Lines { get; }

    /// <summary>Tipo de los movimientos; en una transferencia, el de la salida.</summary>
    public MovementKind? Kind { get; private init; }

    /// <summary>Fecha contable; <c>null</c> = hoy en la zona horaria de la sucursal de cada almacén.</summary>
    public DateOnly? PostingDate { get; private init; }

    /// <summary>Solo en reservas.</summary>
    public DateTimeOffset? ExpiresAt { get; private init; }

    public static StockRequest Receipt(
        MovementKind kind, StockSource source, IReadOnlyList<StockLine> lines, DateOnly? postingDate = null) =>
        new(StockOperation.Receive, source, lines) { Kind = OneOf(kind, ReceiptKinds), PostingDate = postingDate };

    public static StockRequest Issue(
        MovementKind kind, StockSource source, IReadOnlyList<StockLine> lines, DateOnly? postingDate = null) =>
        new(StockOperation.Issue, source, lines) { Kind = OneOf(kind, IssueKinds), PostingDate = postingDate };

    /// <summary>Con la fecha del almacén de origen en las dos puntas.</summary>
    public static StockRequest Transfer(StockSource source, IReadOnlyList<StockLine> lines, DateOnly? postingDate = null) =>
        new(StockOperation.Transfer, source, lines) { Kind = MovementKind.TransferOut, PostingDate = postingDate };

    /// <param name="source">Documento que reserva.</param>
    /// <param name="lines">Lo que se aparta.</param>
    /// <param name="expiresAt">Desde entonces se suelta sola. Hasta que eso pase se puede despachar.</param>
    public static StockRequest Reservation(StockSource source, IReadOnlyList<StockLine> lines, DateTimeOffset expiresAt) =>
        new(StockOperation.Reserve, source, lines) { ExpiresAt = expiresAt };

    private static MovementKind OneOf(MovementKind kind, MovementKind[] allowed) =>
        allowed.Contains(kind) ? kind : throw new ArgumentException($"El tipo {kind} no es de esta operación.", nameof(kind));
}
