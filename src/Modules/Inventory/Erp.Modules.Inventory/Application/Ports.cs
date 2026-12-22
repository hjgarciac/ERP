using System.Data.Common;
using Erp.Modules.Inventory.Contracts;
using Erp.Modules.Inventory.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Inventory.Application;

/// <summary>Único que escribe existencias. Cada operación se hace entera o no deja nada, con la transacción de quien llama.</summary>
internal interface IStockLedger
{
    /// <summary>Entradas, salidas y transferencias.</summary>
    Task<Result<StockMoved>> MoveAsync(PreparedStock prepared, DbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// Varias operaciones del mismo documento (un ajuste que mete y saca) con un solo orden de bloqueo: dos documentos así no
    /// se interbloquean. Los índices de línea de cada una deben ser distintos: así se reconoce cada línea en el resultado.
    /// </summary>
    Task<Result<StockMoved>> MoveManyAsync(
        IReadOnlyList<PreparedStock> operations, DbTransaction transaction, CancellationToken cancellationToken);

    Task<Result<StockReserved>> ReserveAsync(PreparedStock prepared, DbTransaction transaction, CancellationToken cancellationToken);

    Task<Result> ReleaseAsync(IReadOnlyCollection<Guid> reservationIds, DbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Suelta hasta <paramref name="limit"/> reservas vencidas, en su propia transacción.</summary>
    /// <returns>Cuántas soltó.</returns>
    Task<int> ExpireAsync(int limit, CancellationToken cancellationToken);
}

internal interface IStockReader
{
    /// <summary>Lo disponible de un producto en un almacén, por ubicación y lote.</summary>
    Task<IReadOnlyList<StockBatch>> ListBatchesAsync(Guid productId, Guid warehouseId, CancellationToken cancellationToken);

    Task<IReadOnlyList<StockAvailability>> GetAvailabilityAsync(
        IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken);

    Task<IReadOnlyList<StockReservationState>> FindReservationsAsync(
        IReadOnlyCollection<Guid> reservationIds, CancellationToken cancellationToken);

    Task<IReadOnlyList<SourceLot>> FindLotsAsync(StockSource source, CancellationToken cancellationToken);

    Task<IReadOnlyList<IssuedStock>> FindIssuedAsync(StockSource source, CancellationToken cancellationToken);
}

/// <summary>
/// Documentos de inventario (ajustes, conteos, transferencias, periodos) del tenant actual. Lo que devuelven las lecturas queda
/// en seguimiento, para cambiarlo dentro de <see cref="ExecuteAsync{T}"/>.
/// </summary>
internal interface IInventoryDocuments
{
    void Add(object entity);

    uint GetRowVersion(object entity);

    /// <summary>Al guardar, falla con conflicto si otro lo cambió desde esa versión.</summary>
    void ExpectRowVersion(object entity, uint rowVersion);

    /// <summary>Lo guarda aunque solo cambien sus hijas: así su versión detecta otra escritura simultánea.</summary>
    void Touch(object entity);

    Task<StockAdjustment?> FindAdjustmentAsync(Guid id, CancellationToken cancellationToken);

    Task<StockCount?> FindCountAsync(Guid id, CancellationToken cancellationToken);

    Task<StockTransfer?> FindTransferAsync(Guid id, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<Guid, string>> ReadLotNumbersAsync(IReadOnlyCollection<Guid> lotIds, CancellationToken cancellationToken);

    /// <summary>Si la empresa ya tiene algún movimiento que no sea de saldo inicial.</summary>
    Task<bool> HasDocumentMovementsAsync(Guid companyId, CancellationToken cancellationToken);

    Task<InventoryAlert?> FindAlertAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>De la empresa, del más reciente al más antiguo.</summary>
    Task<IReadOnlyList<InventoryPeriod>> ListPeriodsAsync(Guid companyId, CancellationToken cancellationToken);

    /// <summary>
    /// En una transacción del tenant: si <paramref name="work"/> termina bien, guarda los cambios y confirma; si no, revierte
    /// todo, también lo que movió el libro.
    /// </summary>
    Task<Result<T>> ExecuteAsync<T>(Func<DbTransaction, CancellationToken, Task<Result<T>>> work, CancellationToken cancellationToken);
}

/// <summary>SQL de las hojas de conteo: congelar y capturar sin perder conteos simultáneos.</summary>
internal interface ICountSheets
{
    /// <summary>Lo que hay ahora en el almacén (o en esa ubicación), por ubicación y lote; incluye lo que quedó en cero.</summary>
    Task<IReadOnlyList<FrozenStock>> ReadStockAsync(Guid warehouseId, Guid? locationId, DbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Bloquea el conteo: las capturas esperan a la conciliación y viceversa.</summary>
    /// <returns>Su estado, o <c>null</c> si no existe.</returns>
    Task<CountStatus?> LockAsync(Guid countId, bool exclusive, DbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// Suma (o fija) lo contado en una línea. Si el producto no estaba en la hoja la agrega, con lo que el sistema tenía al
    /// congelar: lo de ahora menos lo que se movió después.
    /// </summary>
    Task<CountLineState> CaptureAsync(Guid countId, CountCapture capture, DbTransaction transaction, CancellationToken cancellationToken);

    Task<Guid?> FindLotAsync(Guid productId, string number, DbTransaction transaction, CancellationToken cancellationToken);
}

internal sealed record FrozenStock(Guid ProductId, Guid? LocationId, Guid? LotId, decimal OnHand);

/// <param name="Quantity">En la unidad base.</param>
/// <param name="Replace">Fija la cantidad en vez de sumarla (corrección).</param>
internal sealed record CountCapture(
    Guid ProductId, Guid WarehouseId, Guid? LocationId, Guid? LotId, decimal Quantity, bool Replace, Guid UserId, DateTimeOffset FrozenAt,
    DateTimeOffset Now);

internal sealed record CountLineState(Guid LineId, Guid ProductId, Guid? LocationId, Guid? LotId, decimal Theoretical, decimal Counted);

/// <summary>Cierre de periodos: instantáneas y lo que lo impide.</summary>
internal interface IPeriodClosing
{
    /// <summary>Candado exclusivo del periodo de la empresa: espera a los documentos en curso y detiene los nuevos.</summary>
    Task LockAsync(Guid companyId, DbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Recálculos de costo pendientes que tocan el periodo.</summary>
    Task<int> CountPendingRecalculationsAsync(Guid companyId, DateOnly through, DbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Ajustes por aprobar con fecha en el periodo.</summary>
    Task<int> CountPendingAdjustmentsAsync(Guid companyId, DateOnly from, DateOnly through, DbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Saldo y valor de cada lugar y de cada llave de costo al final del periodo, desde la instantánea anterior.</summary>
    Task<int> TakeSnapshotsAsync(InventoryPeriod period, DateOnly? previousEnd, DbTransaction transaction, CancellationToken cancellationToken);

    Task DeleteSnapshotsAsync(Guid companyId, DateOnly periodEnd, DbTransaction transaction, CancellationToken cancellationToken);
}

/// <summary>Trabajo de recálculo de costos (worker).</summary>
internal interface ICostRecalculator
{
    Task<IReadOnlyList<Guid>> ListPendingAsync(int limit, CancellationToken cancellationToken);

    /// <returns><c>false</c> si ya no estaba pendiente o lo tiene otro worker.</returns>
    Task<bool> RunAsync(Guid recalculationId, CancellationToken cancellationToken);

    Task FailAsync(Guid recalculationId, Exception error, CancellationToken cancellationToken);

    Task<int> AlertNegativeStockAsync(CancellationToken cancellationToken);
}
