using System.Data.Common;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Inventory.Contracts;

/// <summary>
/// Existencias del tenant actual, para los módulos que las mueven. No comprueba permisos: ya lo hizo quien llama.
/// <para>
/// Todo se hace en dos tiempos. <see cref="PrepareAsync"/> valida y lee lo de otros módulos ANTES de abrir la transacción del
/// documento; las demás operaciones van dentro de ella y solo usan su conexión. Si una falla no deja nada a medias, pero el
/// documento tampoco debe confirmarse: quien llama revierte su transacción, y con ella el consecutivo.
/// </para>
/// <para>
/// Llame una sola vez a cada operación por transacción, con todas las líneas: dentro de una llamada los saldos se bloquean
/// siempre en el mismo orden, y así dos documentos con los mismos productos no se interbloquean. Conviene hacerlo lo más tarde
/// posible y terminar pronto.
/// </para>
/// </summary>
public interface IInventoryApi
{
    /// <summary>Valida la operación y reúne lo que necesita. No cambia ni aparta nada.</summary>
    Task<Result<IPreparedStock>> PrepareAsync(StockRequest request, CancellationToken cancellationToken);

    /// <summary>Registra entradas. Crea los lotes y las series que no existan.</summary>
    /// <param name="prepared">De <see cref="StockRequest.Receipt"/>.</param>
    /// <param name="transaction">Transacción abierta del documento, con el tenant ya fijado.</param>
    /// <param name="cancellationToken">Cancelación.</param>
    Task<Result<StockMoved>> ReceiveAsync(IPreparedStock prepared, DbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// Registra salidas. Si no alcanza falla con <see cref="InventoryErrors.InsufficientStock"/>: de dos documentos que quieren la
    /// última unidad, solo uno la obtiene.
    /// </summary>
    /// <param name="prepared">De <see cref="StockRequest.Issue"/>.</param>
    /// <param name="transaction">Transacción abierta del documento, con el tenant ya fijado.</param>
    /// <param name="cancellationToken">Cancelación.</param>
    Task<Result<StockMoved>> IssueAsync(IPreparedStock prepared, DbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Pasa existencias de un lugar a otro en el mismo momento, sin dejarlas en tránsito.</summary>
    /// <param name="prepared">De <see cref="StockRequest.Transfer"/>.</param>
    /// <param name="transaction">Transacción abierta del documento, con el tenant ya fijado.</param>
    /// <param name="cancellationToken">Cancelación.</param>
    Task<Result<StockMoved>> TransferAsync(IPreparedStock prepared, DbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Aparta existencias. Nunca más de lo disponible, aunque el almacén permita stock negativo.</summary>
    /// <param name="prepared">De <see cref="StockRequest.Reservation"/>.</param>
    /// <param name="transaction">Transacción abierta del documento, con el tenant ya fijado.</param>
    /// <param name="cancellationToken">Cancelación.</param>
    Task<Result<StockReserved>> ReserveAsync(IPreparedStock prepared, DbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Suelta lo que quede de esas reservas. Las que ya no estaban activas se dejan como están.</summary>
    Task<Result> ReleaseAsync(IReadOnlyCollection<Guid> reservationIds, DbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// De qué ubicaciones y lotes tomar una cantidad en un almacén: primero lo que vence antes, sin contar lo vencido ni lo
    /// reservado. Es una sugerencia: no aparta nada.
    /// </summary>
    Task<Result<StockSuggestion>> SuggestAsync(StockNeed need, CancellationToken cancellationToken);

    /// <summary>Existencias por producto y almacén. Los almacenes donde nunca hubo no vienen en la respuesta.</summary>
    Task<IReadOnlyList<StockAvailability>> GetAvailabilityAsync(IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken);

    /// <summary>
    /// Qué apartó cada reserva y cuánto le queda, para despachar del mismo saldo. Las que no existen no vienen en la respuesta.
    /// Es una lectura: al despachar se vuelve a comprobar con la reserva bloqueada.
    /// </summary>
    Task<IReadOnlyList<StockReservationState>> FindReservationsAsync(IReadOnlyCollection<Guid> reservationIds, CancellationToken cancellationToken);

    /// <summary>De qué lotes salió o qué lotes apartó un documento, por línea: para mostrarlo en su detalle.</summary>
    Task<IReadOnlyList<SourceLot>> FindLotsAsync(StockSource source, CancellationToken cancellationToken);

    /// <summary>
    /// Lo que salió con un documento (sus salidas, no sus entradas), por línea, lugar, lote y serie, con el costo unitario con que
    /// salió: lo que necesita una devolución o una anulación para reingresarlo al costo de salida original y no al actual.
    /// </summary>
    Task<IReadOnlyList<IssuedStock>> FindIssuedAsync(StockSource source, CancellationToken cancellationToken);
}

/// <summary>Cantidad de un lote movida o reservada por una línea de un documento.</summary>
/// <param name="ProductId">El de la línea, o el componente si la línea es un kit.</param>
/// <param name="Quantity">En la unidad base, sin signo.</param>
/// <param name="Reserved"><c>true</c> si viene de una reserva y no de un movimiento.</param>
public sealed record SourceLot(Guid? SourceLineId, Guid ProductId, string LotNumber, DateOnly? ExpiresOn, decimal Quantity, bool Reserved);

/// <summary>Lo que salió de un lugar con una línea de un documento.</summary>
/// <param name="SourceLineId">Línea del documento que lo sacó.</param>
/// <param name="ProductId">El de la línea, o el componente si la línea es un kit.</param>
/// <param name="LotNumber"><c>null</c> si el producto no lleva lotes.</param>
/// <param name="Serial"><c>null</c> si el producto no lleva series; si las lleva, una fila por serie.</param>
/// <param name="Quantity">En la unidad base, sin signo.</param>
/// <param name="UnitCost">Por unidad base, en la moneda de la empresa, con que salió (8 decimales).</param>
public sealed record IssuedStock(
    Guid? SourceLineId, Guid ProductId, StockPlace Place, string? LotNumber, DateOnly? ExpiresOn, string? Serial, decimal Quantity, decimal UnitCost);

/// <param name="LotNumber"><c>null</c> si el producto no lleva lotes.</param>
/// <param name="Remaining">Lo que falta por despachar, en la unidad base; 0 si ya no está activa.</param>
public sealed record StockReservationState(
    Guid Id, Guid ProductId, StockPlace Place, string? LotNumber, DateOnly? ExpiresOn, decimal Remaining, bool IsActive);

/// <summary>Operación ya validada. Sirve para una transacción, o para volver a intentarla si se revirtió.</summary>
public interface IPreparedStock
{
    StockOperation Operation { get; }

    StockSource Source { get; }
}

/// <param name="Warnings">Lo que conviene que sepa el usuario, aunque no impida la operación.</param>
public sealed record StockMoved(IReadOnlyList<StockWarning> Warnings)
{
    /// <summary>
    /// Valor de cada línea al costo promedio vigente, en la moneda de la empresa: en una salida o una transferencia, el de lo que
    /// salió; en una entrada, el de lo que entró. Un recálculo posterior puede cambiarlo (ver <c>cost_revaluation</c>).
    /// </summary>
    public IReadOnlyList<StockLineCost> Costs { get; init; } = [];
}

/// <param name="LineIndex">Línea de la petición, desde 0.</param>
/// <param name="QtyBase">Cantidad en la unidad base, siempre positiva.</param>
/// <param name="Value">Valor total, redondeado a 4 decimales.</param>
/// <param name="UnitCost">Por unidad base, con 8 decimales.</param>
public sealed record StockLineCost(int LineIndex, decimal QtyBase, decimal Value, decimal UnitCost);

/// <param name="ReservationIds">Una por línea, en el mismo orden.</param>
/// <param name="Warnings">Lo que conviene que sepa el usuario, aunque no impida la operación.</param>
public sealed record StockReserved(IReadOnlyList<Guid> ReservationIds, IReadOnlyList<StockWarning> Warnings);

/// <param name="Code">Uno de los de este tipo; es contrato público.</param>
/// <param name="LineIndex">Línea de la petición, desde 0.</param>
/// <param name="ExpiresOn">Último día del lote.</param>
public sealed record StockWarning(string Code, int LineIndex, string Sku, string LotNumber, DateOnly ExpiresOn)
{
    /// <summary>El lote ya había vencido en la fecha contable del movimiento.</summary>
    public const string LotExpired = "lot_expired";
}

/// <param name="Quantity">En <paramref name="Unit"/>.</param>
public sealed record StockNeed(Guid ProductId, Guid WarehouseId, decimal Quantity, string Unit);

/// <param name="Missing">Lo que falta por cubrir, en la unidad base; 0 si alcanza.</param>
/// <param name="BaseUnit">Unidad de todas las cantidades de la respuesta.</param>
public sealed record StockSuggestion(IReadOnlyList<StockAllocation> Allocations, decimal Missing, string BaseUnit)
{
    /// <summary>Código del almacén, para explicar lo que falta.</summary>
    public string WarehouseCode { get; init; } = string.Empty;
}

/// <param name="LocationId"><c>null</c> = directamente en el almacén.</param>
/// <param name="LotNumber"><c>null</c> si el producto no lleva lotes.</param>
public sealed record StockAllocation(Guid? LocationId, string? LotNumber, DateOnly? ExpiresOn, decimal Quantity);

/// <summary>Existencias de un producto en un almacén, en su unidad base.</summary>
public sealed record StockAvailability(Guid ProductId, Guid WarehouseId, decimal OnHand, decimal Reserved, decimal InTransit)
{
    /// <summary>Lo que se puede despachar sin quitarle nada a otro documento. Incluye los lotes vencidos.</summary>
    public decimal Available => OnHand - Reserved;
}
