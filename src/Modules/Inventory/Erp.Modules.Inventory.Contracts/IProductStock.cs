using System.Data.Common;

namespace Erp.Modules.Inventory.Contracts;

/// <summary>Existencias de los productos, para que Catalog sepa si puede cambiar cómo se controlan.</summary>
public interface IProductStock
{
    /// <summary>
    /// Si alguno tiene existencias, positivas o negativas, en cualquier almacén del tenant, incluidas las reservadas y las que
    /// están en tránsito. Desde aquí y hasta que termine la transacción nadie más mueve esos productos: lo que se decida con la
    /// respuesta sigue siendo cierto al confirmarla.
    /// </summary>
    /// <param name="productIds">Productos; una variante es un producto más.</param>
    /// <param name="transaction">Transacción abierta del cambio, con el tenant ya fijado.</param>
    /// <param name="cancellationToken">Cancelación.</param>
    Task<bool> HasStockAsync(IReadOnlyCollection<Guid> productIds, DbTransaction transaction, CancellationToken cancellationToken);
}
