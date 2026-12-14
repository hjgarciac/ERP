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
}
